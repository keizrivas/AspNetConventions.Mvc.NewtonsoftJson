using System;
using System.Collections.Generic;
using System.Globalization;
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
        private readonly IgnoreCondition _globalCondition;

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
        /// <param name="globalCondition">The ignore condition of the properties without one of their own.</param>
        public ConventionContractResolver(
            JsonTypeRulesSnapshot rules,
            NamingStrategy? namingStrategy = null,
            JsonSerializationHooks? hooks = null,
            IgnoreCondition globalCondition = IgnoreCondition.Never)
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _hooks = hooks;
            _globalCondition = globalCondition;
            NamingStrategy = namingStrategy;
        }

        /// <summary>
        /// Gets or sets the settings that use this resolver. They are read when a contract is created,
        /// after the configure delegates ran.
        /// </summary>
        internal JsonSerializerSettings? Settings { get; set; }

        /// <summary>
        /// Gets whether enum dictionary keys are converted even when the other keys are not.
        /// </summary>
        /// <remarks>
        /// The enum converter of System.Text.Json also names the keys, whatever the dictionary key policy is.
        /// </remarks>
        internal bool ConvertEnumKeys { get; init; }

        /// <summary>
        /// Creates the contract of a dictionary.
        /// </summary>
        protected override JsonDictionaryContract CreateDictionaryContract(Type objectType)
        {
            var contract = base.CreateDictionaryContract(objectType);
            if (ConvertEnumKeys && contract.DictionaryKeyType?.IsEnum == true && NamingStrategy is { } namingStrategy)
            {
                contract.DictionaryKeyResolver = key => namingStrategy.GetPropertyName(key, hasSpecifiedName: false);
            }

            return contract;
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

            var hasOrderRule = false;
            foreach (var property in properties)
            {
                hasOrderRule |= ApplyRules(type, property);
            }

            // base.CreateProperties already ordered the list, so it has to be sorted again when a rule assigned
            // a different Order. The rules count properties without an order as 0, as System.Text.Json does,
            // while Json.NET counts them as -1.
            var ordered = hasOrderRule
                ? properties.OrderBy(p => p.Order ?? 0).ToList()
                : properties;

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
        /// <returns><see langword="true"/> if a rule assigned the order of the property.</returns>
        private bool ApplyRules(Type type, JsonProperty property)
        {
            // Json.NET already carries the CLR member name, so no reverse name map is needed here.
            var clrName = property.UnderlyingName ?? property.PropertyName!;
            var propertyType = property.PropertyType;

            if (propertyType is null)
            {
                return false;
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

            // TypeIgnoreRules: highest priority, but it never shows a property that is always ignored.
            var typeIgnoreCondition = ResolveTypeIgnoreCondition(propertyType);
            if (typeIgnoreCondition.HasValue && condition != IgnoreCondition.Always)
            {
                condition = typeIgnoreCondition;
            }

            var typeCondition = typeIgnoreCondition.HasValue
                ? null
                : ResolveAdditionalTypeIgnoreCondition(propertyType);

            // ShouldSerializeProperty hook
            if (_hooks?.ShouldSerializeProperty != null || condition.HasValue || typeCondition.HasValue)
            {
                SetShouldSerialize(property, propertyType, condition, typeCondition, _hooks?.ShouldSerializeProperty, type, clrName);
            }

            return typeRule?.Order.HasValue == true;
        }

        /// <summary>
        /// Creates the contract of an object and applies the global ignore condition to its properties.
        /// </summary>
        protected override JsonObjectContract CreateObjectContract(Type objectType)
        {
            var contract = base.CreateObjectContract(objectType);
            ApplyGlobalIgnoreCondition(contract);
            return contract;
        }

        /// <summary>
        /// Makes the global ignore condition apply only when writing.
        /// </summary>
        /// <remarks>
        /// Json.NET also uses <c>Ignore</c> when reading: a <c>null</c> or a default value sent by the client would be
        /// dropped, and the property would keep its initial value. Settings of the application (attributes or the
        /// configure delegate) keep the meaning they have in Json.NET.
        /// </remarks>
        private void ApplyGlobalIgnoreCondition(JsonObjectContract contract)
        {
            if (Settings is null || _globalCondition == IgnoreCondition.Never)
            {
                return;
            }

            var ignoreNull = Settings.NullValueHandling == NullValueHandling.Ignore
                && contract.ItemNullValueHandling is null;
            var ignoreDefault = _globalCondition != IgnoreCondition.WhenWritingNull
                && Settings.DefaultValueHandling == DefaultValueHandling.Ignore;

            foreach (var property in contract.Properties)
            {
                if (property.PropertyType is not { } type || property.ValueProvider is not { } valueProvider || !property.Readable)
                {
                    continue;
                }

                // A property that cannot be null keeps ignoring a null sent by the client, instead of rejecting it
                var skipNull = ignoreNull && property.NullValueHandling is null
                    && (!type.IsValueType || Nullable.GetUnderlyingType(type) != null);
                var skipDefault = ignoreDefault && property.DefaultValueHandling is null;

                if (!skipNull && !skipDefault)
                {
                    continue;
                }

                if (skipNull)
                {
                    property.NullValueHandling = NullValueHandling.Include;
                }

                if (skipDefault)
                {
                    property.DefaultValueHandling = DefaultValueHandling.Include;
                }

                var defaultValue = property.DefaultValue;
                var shouldSerialize = property.ShouldSerialize;

                property.ShouldSerialize = instance =>
                {
                    var value = valueProvider.GetValue(instance);

                    if ((skipNull && value is null) || (skipDefault && IsJsonDefault(value, defaultValue, type)))
                    {
                        return false;
                    }

                    return shouldSerialize?.Invoke(instance) ?? true;
                };
            }
        }

        /// <summary>
        /// Determines whether Json.NET considers a value the default one, which <c>[DefaultValue]</c> can change.
        /// </summary>
        private static bool IsJsonDefault(object? value, object? defaultValue, Type propertyType)
        {
            if (defaultValue is null)
            {
                return IsDefaultValue(value, propertyType);
            }

            // The attribute can hold another integer type, such as [DefaultValue(5)] on a long
            return Equals(value, defaultValue)
                || (IsInteger(value) && IsInteger(defaultValue)
                    && Convert.ToDecimal(value, CultureInfo.InvariantCulture)
                        == Convert.ToDecimal(defaultValue, CultureInfo.InvariantCulture));

            static bool IsInteger(object? number)
                => Convert.GetTypeCode(number) is >= TypeCode.SByte and <= TypeCode.UInt64;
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
            IgnoreCondition? typeCondition,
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

            // The ShouldSerialize{Name} method of the type, unless a rule replaces it
            var shouldSerialize = condition.HasValue ? null : property.ShouldSerialize;

            property.ShouldSerialize = instance =>
            {
                // Always never reads the value.
                if (condition == IgnoreCondition.Always || typeCondition == IgnoreCondition.Always)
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

                if (typeCondition.HasValue &&
                    !ShouldSerializeProperty(value, propertyType, typeCondition.Value))
                {
                    return false;
                }

                if (shouldSerialize?.Invoke(instance) == false)
                {
                    return false;
                }

                return hook == null || hook(instance, value, clrName, declaringType);
            };
        }

        /// <summary>
        /// Combines the per-property rules registered for <paramref name="clrPropertyName"/> in the inheritance
        /// chain (and interfaces) of <paramref name="type"/>.
        /// </summary>
        /// <remarks>
        /// Each setting comes from the most derived type that sets it, so a rule that only changes the order
        /// of a property does not cancel the ignore condition of its base type.
        /// </remarks>
        private JsonPropertyTypeRule? ResolvePropertyRule(Type type, string clrPropertyName)
        {
            JsonPropertyTypeRule? result = null;

            for (var current = type; current != null; current = current.BaseType)
            {
                AddRules(current);
            }

            foreach (var iface in type.GetInterfaces())
            {
                AddRules(iface);
            }

            return result;

            void AddRules(Type declaringType)
            {
                // A closed generic type is more specific than its open definition
                AddRule(declaringType);
                if (declaringType.IsGenericType)
                {
                    AddRule(declaringType.GetGenericTypeDefinition());
                }
            }

            void AddRule(Type key)
            {
                if (_rules.PropertyRules.TryGetValue(key, out var props) &&
                    props.TryGetValue(clrPropertyName, out var rule))
                {
                    result = result is null
                        ? rule
                        : new JsonPropertyTypeRule(
                            result.Ignore ?? rule.Ignore,
                            result.Name ?? rule.Name,
                            result.Order ?? rule.Order);
                }
            }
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
        /// Checks <c>TypeIgnoreRules</c> for closed generic types and for the underlying type of nullable values,
        /// which <see cref="ResolveTypeIgnoreCondition"/> does not match.
        /// </summary>
        /// <remarks>
        /// This condition is added to the other rules of the property instead of replacing them, so it can only
        /// hide more values.
        /// </remarks>
        private IgnoreCondition? ResolveAdditionalTypeIgnoreCondition(Type propertyValueType)
        {
            if (_rules.TypeIgnoreRules.TryGetValue(propertyValueType, out var rule))
            {
                return rule;
            }

            var valueType = Nullable.GetUnderlyingType(propertyValueType) ?? propertyValueType;
            for (var current = valueType; current != null; current = current.BaseType)
            {
                if (_rules.TypeIgnoreRules.TryGetValue(current, out rule))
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
