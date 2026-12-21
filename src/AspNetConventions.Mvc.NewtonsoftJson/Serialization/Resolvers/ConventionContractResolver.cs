using System;
using System.Collections.Generic;
using System.Linq;
using AspNetConventions.Core.Enums.Json;
using AspNetConventions.Core.Hooks;
using AspNetConventions.Serialization.Resolvers;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace AspNetConventions.Mvc.NewtonsoftJson.Serialization.Resolvers
{
    /// <summary>
    /// Resolves Json.NET contracts with per-type, global, and type-level configuration rules.
    /// </summary>
    /// <remarks>
    /// This is the Json.NET counterpart of the System.Text.Json <c>JsonTypeInfoResolver</c>.
    /// It consumes the exact same <see cref="JsonTypeRulesSnapshot"/> so both serializers
    /// produce the same names, ordering and ignore behaviour.
    /// </remarks>
    internal sealed class ConventionContractResolver : DefaultContractResolver
    {
        private readonly JsonTypeRulesSnapshot _rules;
        private readonly JsonSerializationHooks? _hooks;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConventionContractResolver"/> class.
        /// </summary>
        /// <param name="rules">
        /// The immutable snapshot of all rules collected at startup via
        /// <c>ConfigureTypes</c> and <c>ScanAssemblies</c>.
        /// </param>
        /// <param name="namingStrategy">The naming strategy applied to property and dictionary names.</param>
        /// <param name="hooks">
        /// Optional hooks for extending the resolution pipeline with custom logic.
        /// </param>
        public ConventionContractResolver(
            JsonTypeRulesSnapshot rules,
            NamingStrategy? namingStrategy = null,
            JsonSerializationHooks? hooks = null)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _hooks = hooks;
            NamingStrategy = namingStrategy;
        }

        /// <summary>
        /// Creates the properties for <paramref name="type"/> with all configured rules applied.
        /// </summary>
        protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization memberSerialization)
        {
            var properties = base.CreateProperties(type, memberSerialization);

            // ShouldSerializeType hook
            if (_hooks?.ShouldSerializeType != null && !_hooks.ShouldSerializeType(type))
            {
                return properties;
            }

            foreach (var property in properties)
            {
                ApplyRules(type, property);
            }

            // base.CreateProperties already ordered the list, so it has to be sorted again
            // now that the rules may have assigned a different Order.
            var ordered = properties.OrderBy(p => p.Order ?? -1).ToList();

            // OnTypeResolved hook
            if (_hooks?.OnTypeResolved != null)
            {
                var names = new List<string>(ordered.Count);
                foreach (var property in ordered)
                {
                    names.Add(property.PropertyName!);
                }
                _hooks.OnTypeResolved(type, names);
            }

            return ordered;
        }

        /// <summary>
        /// Applies the naming, ordering, ignore and hook rules to a single property.
        /// </summary>
        private void ApplyRules(Type type, JsonProperty property)
        {
            // Json.NET already carries the CLR member name, so no reverse name map is needed here.
            var clrName = property.UnderlyingName ?? property.PropertyName!;
            var propertyType = property.PropertyType;

            if (propertyType is null)
            {
                return;
            }

            // TypeIgnoreRules: highest priority, checked first.
            var typeIgnoreCondition = ResolveTypeIgnoreCondition(propertyType);
            if (typeIgnoreCondition.HasValue)
            {
                SetShouldSerialize(property, propertyType, typeIgnoreCondition.Value, hook: null, type, clrName);
                return;
            }

            // Per-type per-property rule.
            var typeRule = ResolvePropertyRule(type, clrName);

            if (typeRule is not null)
            {
                if (typeRule.Name is not null)
                {
                    property.PropertyName = typeRule.Name;
                }

                if (typeRule.Order.HasValue)
                {
                    property.Order = typeRule.Order.Value;
                }
            }

            // ResolvePropertyName hook
            if (_hooks?.ResolvePropertyName != null)
            {
                var overrideName = _hooks.ResolvePropertyName(clrName, type);
                if (overrideName is not null)
                {
                    property.PropertyName = overrideName;
                }
            }

            // Ignore condition.
            var condition = typeRule?.Ignore
                ?? ResolveGlobalIgnoreCondition(clrName, property.PropertyName!);

            // ShouldSerializeProperty hook
            if (_hooks?.ShouldSerializeProperty != null || condition.HasValue)
            {
                SetShouldSerialize(property, propertyType, condition, _hooks?.ShouldSerializeProperty, type, clrName);
            }
        }

        /// <summary>
        /// Installs a <see cref="JsonProperty.ShouldSerialize"/> predicate that evaluates the ignore
        /// condition and then the <c>ShouldSerializeProperty</c> hook.
        /// </summary>
        /// <remarks>
        /// Json.NET hands <see cref="JsonProperty.ShouldSerialize"/> the declaring instance rather than
        /// the property value, so the value is pulled through the property's value provider.
        /// The per-property null/default handling is forced to <c>Include</c> so the predicate stays
        /// the single source of truth, mirroring how System.Text.Json lets an explicit
        /// <c>ShouldSerialize</c> win over <c>DefaultIgnoreCondition</c>.
        /// </remarks>
        private static void SetShouldSerialize(
            JsonProperty property,
            Type propertyType,
            IgnoreCondition? condition,
            Func<object, object?, string, Type, bool>? hook,
            Type declaringType,
            string clrName)
        {
            var valueProvider = property.ValueProvider;
            if (valueProvider is null)
            {
                return;
            }

            if (condition.HasValue)
            {
                property.NullValueHandling = NullValueHandling.Include;
                property.DefaultValueHandling = DefaultValueHandling.Include;
            }

            property.ShouldSerialize = instance =>
            {
                // Always never reads the value.
                if (condition == IgnoreCondition.Always)
                {
                    return false;
                }

                var value = valueProvider.GetValue(instance);

                // Ignore condition takes priority over the global hook.
                if (condition.HasValue &&
                    !ShouldSerializeProperty(value, propertyType, condition.Value))
                {
                    return false;
                }

                return hook == null || hook(instance, value, clrName, declaringType);
            };
        }

        /// <summary>
        /// Walks the inheritance chain (and interfaces) of <paramref name="type"/> looking for
        /// a per-property rule registered for <paramref name="clrPropertyName"/>.
        /// </summary>
        private JsonPropertyTypeRule? ResolvePropertyRule(Type type, string clrPropertyName)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var key = current.IsGenericType ? current.GetGenericTypeDefinition() : current;

                if (_rules.PropertyRules.TryGetValue(key, out var props) &&
                    props.TryGetValue(clrPropertyName, out var rule))
                {
                    return rule;
                }
            }

            foreach (var iface in type.GetInterfaces())
            {
                var key = iface.IsGenericType ? iface.GetGenericTypeDefinition() : iface;

                if (_rules.PropertyRules.TryGetValue(key, out var props) &&
                    props.TryGetValue(clrPropertyName, out var rule))
                {
                    return rule;
                }
            }

            return null;
        }

        /// <summary>
        /// Checks <c>TypeIgnoreRules</c> by walking the VALUE TYPE's inheritance chain.
        /// Returns on the first match.
        /// </summary>
        private IgnoreCondition? ResolveTypeIgnoreCondition(Type propertyValueType)
        {
            for (var current = propertyValueType; current != null; current = current.BaseType)
            {
                var key = current.IsGenericType ? current.GetGenericTypeDefinition() : current;

                if (_rules.TypeIgnoreRules.TryGetValue(key, out var rule))
                {
                    return rule;
                }
            }

            return null;
        }

        /// <summary>
        /// Checks <c>GlobalPropertyIgnoreRules</c>.
        /// Tries the CLR name first (e.g. <c>StatusCode</c>) so callers can use C# names,
        /// then falls back to the JSON name (e.g. <c>status_code</c>).
        /// </summary>
        private IgnoreCondition? ResolveGlobalIgnoreCondition(
            string clrPropertyName,
            string jsonPropertyName)
        {
            if (_rules.GlobalPropertyIgnoreRules.TryGetValue(clrPropertyName, out var rule) ||
                _rules.GlobalPropertyIgnoreRules.TryGetValue(jsonPropertyName, out rule))
            {
                return rule;
            }

            return null;
        }

        /// <summary>
        /// Determines whether a property should be serialized based on the ignore condition.
        /// </summary>
        /// <param name="value">The property value to check.</param>
        /// <param name="propertyType">The type of the property.</param>
        /// <param name="condition">The ignore condition to apply.</param>
        /// <returns>true if the property should be serialized; otherwise, false.</returns>
        private static bool ShouldSerializeProperty(
            object? value,
            Type propertyType,
            IgnoreCondition condition)
        {
            return condition switch
            {
                IgnoreCondition.Never => true,
                IgnoreCondition.WhenWritingDefault => !IsDefaultValue(value, propertyType),
                IgnoreCondition.WhenWritingNull => value is not null,
                IgnoreCondition.Always => false,
                _ => true
            };
        }

        /// <summary>
        /// Determines whether a value is the default value for its type.
        /// </summary>
        /// <param name="value">The value to check.</param>
        /// <param name="propertyType">The type of the property.</param>
        /// <returns>true if the value is the default for its type; otherwise, false.</returns>
        private static bool IsDefaultValue(object? value, Type propertyType)
        {
            if (value is null)
            {
                return !propertyType.IsValueType ||
                       Nullable.GetUnderlyingType(propertyType) != null;
            }

            if (!propertyType.IsValueType)
            {
                return false;
            }

            return value.Equals(Activator.CreateInstance(propertyType));
        }
    }
}
