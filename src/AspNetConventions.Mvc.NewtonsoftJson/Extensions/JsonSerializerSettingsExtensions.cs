using System;
using Newtonsoft.Json;

namespace AspNetConventions.Mvc.NewtonsoftJson.Extensions
{
    /// <summary>
    /// Provides extension methods for <see cref="JsonSerializerSettings"/> configuration and manipulation.
    /// </summary>
    internal static class JsonSerializerSettingsExtensions
    {
        /// <summary>
        /// Applies configuration settings from one <see cref="JsonSerializerSettings"/> instance to another.
        /// </summary>
        /// <param name="target">The target <see cref="JsonSerializerSettings"/> to apply settings to.</param>
        /// <param name="source">The source <see cref="JsonSerializerSettings"/> to copy settings from.</param>
        /// <returns>The same <see cref="JsonSerializerSettings"/> instance as <paramref name="target"/> for method chaining.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="target"/> or <paramref name="source"/> is null.</exception>
        /// <remarks>
        /// Only the settings the adapter actually drives are copied, so unrelated MVC or user
        /// configuration on <paramref name="target"/> (date handling, culture, reference loop
        /// handling, …) is left untouched.
        /// </remarks>
        internal static JsonSerializerSettings ApplyFrom(
            this JsonSerializerSettings target,
            JsonSerializerSettings source)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(source);

            // Contract: naming, ordering and per-property rules.
            target.ContractResolver = source.ContractResolver;

            // Scalar options
            target.NullValueHandling = source.NullValueHandling;
            target.DefaultValueHandling = source.DefaultValueHandling;
            target.Formatting = source.Formatting;
            target.MaxDepth = source.MaxDepth;
            target.FloatFormatHandling = source.FloatFormatHandling;
            target.FloatParseHandling = source.FloatParseHandling;

            // Converters: append without removing MVC defaults
            foreach (var converter in source.Converters)
            {
                if (!target.Converters.Contains(converter))
                {
                    target.Converters.Add(converter);
                }
            }

            return target;
        }
    }
}
