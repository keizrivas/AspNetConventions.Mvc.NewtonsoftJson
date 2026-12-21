using System;
using AspNetConventions.Core.Abstractions.Contracts;
using Newtonsoft.Json.Serialization;

namespace AspNetConventions.Mvc.NewtonsoftJson.Serialization.Policies
{
    /// <summary>
    /// A Json.NET naming strategy that uses a case converter.
    /// </summary>
    /// <remarks>
    /// This is the Json.NET counterpart of the <c>CustomJsonNamingPolicy</c> used by the
    /// System.Text.Json adapter: both delegate to the same <see cref="ICaseConverter"/>
    /// so property names are identical regardless of the serializer in use.
    /// </remarks>
    /// <param name="converter">The case converter to apply to property names.</param>
    internal sealed class CustomNamingStrategy(ICaseConverter converter) : NamingStrategy
    {
        private readonly ICaseConverter _converter = converter ?? throw new ArgumentNullException(nameof(converter));

        /// <summary>
        /// Converts a property name using the configured case converter.
        /// </summary>
        /// <param name="name">The property name to convert.</param>
        /// <returns>The converted property name.</returns>
        /// <remarks>
        /// This method delegates the actual conversion to the injected ICaseConverter
        /// </remarks>
        protected override string ResolvePropertyName(string name) => _converter.Convert(name);
    }
}
