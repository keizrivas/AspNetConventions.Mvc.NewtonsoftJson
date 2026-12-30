using System;
using System.Collections.Concurrent;
using AspNetConventions.Http.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace AspNetConventions.Mvc.NewtonsoftJson.Serialization.Converters
{
    /// <summary>
    /// A Json.NET converter for <see cref="Metadata"/> that applies the configured naming strategy to
    /// dictionary keys, guaranteeing consistent casing even when
    /// <see cref="NamingStrategy.ProcessDictionaryKeys"/> is not enabled.
    /// </summary>
    internal sealed class MetadataJsonConverter : JsonConverter<Metadata>
    {
        // Pre-computed transformed names for built-in keys — resolved once, reused forever.
        private readonly string _requestTypeKey;
        private readonly string _timestampKey;
        private readonly string _traceIdKey;
        private readonly string _pathKey;
        private readonly string _exceptionKey;

        // Cache for user-added custom keys. Computed once per unique key, thread-safe.
        private readonly ConcurrentDictionary<string, string> _customKeyCache =
            new(StringComparer.Ordinal);

        // Cached delegate
        private readonly Func<string, string> _transformKey;

        /// <summary>
        /// Initializes the converter with the naming strategy that will be applied to all keys.
        /// </summary>
        /// <param name="namingStrategy">
        /// The naming strategy to apply from the enclosing <see cref="JsonSerializerSettings"/>.
        /// When <see langword="null"/>, keys are written as-is.
        /// </param>
        public MetadataJsonConverter(NamingStrategy? namingStrategy)
        {
            // GetDictionaryKey would return the key unchanged when ProcessDictionaryKeys is off
            _transformKey = key => namingStrategy?.GetPropertyName(key, hasSpecifiedName: false) ?? key;
            _requestTypeKey = _transformKey(Metadata.RequestTypeKey);
            _timestampKey = _transformKey(Metadata.TimestampKey);
            _traceIdKey = _transformKey(Metadata.TraceIdKey);
            _pathKey = _transformKey(Metadata.PathKey);
            _exceptionKey = _transformKey(Metadata.ExceptionKey);
        }

        /// <inheritdoc />
        public override Metadata? ReadJson(
            JsonReader reader,
            Type objectType,
            Metadata? existingValue,
            bool hasExistingValue,
            JsonSerializer serializer)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(serializer);

            if (reader.TokenType == JsonToken.Null)
            {
                return null;
            }

            var metadata = hasExistingValue && existingValue is not null
                ? existingValue
                : [];

            while (reader.Read())
            {
                if (reader.TokenType == JsonToken.EndObject)
                {
                    break;
                }

                if (reader.TokenType != JsonToken.PropertyName)
                {
                    continue;
                }

                var key = GetMetadataKey((string)reader.Value!);

                if (!reader.Read())
                {
                    break;
                }

                metadata[key] = serializer.Deserialize<object?>(reader);
            }

            return metadata;
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, Metadata? value, JsonSerializer serializer)
        {
            ArgumentNullException.ThrowIfNull(writer);
            ArgumentNullException.ThrowIfNull(serializer);

            if (value is null)
            {
                writer.WriteNull();
                return;
            }

            writer.WriteStartObject();

            foreach (var (key, val) in value)
            {
                writer.WritePropertyName(GetJsonKey(key));
                serializer.Serialize(writer, val);
            }

            writer.WriteEndObject();
        }

        /// <summary>
        /// Returns the built-in key written as <paramref name="jsonKey"/>. Custom keys are returned as they are,
        /// since their original casing is unknown.
        /// </summary>
        private string GetMetadataKey(string jsonKey)
        {
            return jsonKey == _requestTypeKey ? Metadata.RequestTypeKey
                : jsonKey == _timestampKey ? Metadata.TimestampKey
                : jsonKey == _traceIdKey ? Metadata.TraceIdKey
                : jsonKey == _pathKey ? Metadata.PathKey
                : jsonKey == _exceptionKey ? Metadata.ExceptionKey
                : jsonKey;
        }

        /// <summary>
        /// Returns the transformed JSON key for a given dictionary key.
        /// </summary>
        private string GetJsonKey(string key) => key switch
        {
            Metadata.RequestTypeKey => _requestTypeKey,
            Metadata.TimestampKey => _timestampKey,
            Metadata.TraceIdKey => _traceIdKey,
            Metadata.PathKey => _pathKey,
            Metadata.ExceptionKey => _exceptionKey,
            _ => _customKeyCache.GetOrAdd(key, _transformKey)
        };
    }
}
