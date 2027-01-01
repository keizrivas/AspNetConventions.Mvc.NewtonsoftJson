using System;
using System.Collections.Generic;
using AspNetConventions.Http.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace AspNetConventions.Mvc.NewtonsoftJson.Serialization.Converters
{
    /// <summary>
    /// A Json.NET converter for <see cref="ValidationErrors"/> that applies the configured naming strategy to the
    /// member paths, whatever <see cref="NamingStrategy.ProcessDictionaryKeys"/> is.
    /// </summary>
    /// <param name="namingStrategy">The naming strategy to apply. When <see langword="null"/>, names are written as-is.</param>
    internal sealed class ValidationErrorsJsonConverter(NamingStrategy? namingStrategy) : JsonConverter<ValidationErrors>
    {
        /// <inheritdoc />
        public override ValidationErrors? ReadJson(
            JsonReader reader,
            Type objectType,
            ValidationErrors? existingValue,
            bool hasExistingValue,
            JsonSerializer serializer)
        {
            ArgumentNullException.ThrowIfNull(serializer);

            var errors = serializer.Deserialize<Dictionary<string, string[]>>(reader);
            return errors is null ? null : new ValidationErrors(errors);
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, ValidationErrors? value, JsonSerializer serializer)
        {
            ArgumentNullException.ThrowIfNull(writer);
            ArgumentNullException.ThrowIfNull(serializer);

            if (value is null)
            {
                writer.WriteNull();
                return;
            }

            var errors = value.ConvertKeys(
                name => namingStrategy?.GetPropertyName(name, hasSpecifiedName: false) ?? name,
                type => GetProperties(type, serializer.ContractResolver));

            writer.WriteStartObject();

            foreach (var (path, messages) in errors)
            {
                writer.WritePropertyName(path);
                writer.WriteStartArray();
                foreach (var message in messages)
                {
                    writer.WriteValue(message);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        private static List<(string Name, string JsonName, Type Type)> GetProperties(
            Type type,
            IContractResolver contractResolver)
        {
            var properties = new List<(string Name, string JsonName, Type Type)>();

            try
            {
                if (contractResolver.ResolveContract(type) is JsonObjectContract contract)
                {
                    foreach (var property in contract.Properties)
                    {
                        if (property.PropertyName is not null && property.PropertyType is not null)
                        {
                            properties.Add((property.UnderlyingName ?? property.PropertyName, property.PropertyName, property.PropertyType));
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                // A model bound from a form or the query string may not be serializable. The errors still have to be
                // written, so its names are only converted.
            }

            return properties;
        }
    }
}
