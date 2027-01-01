using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AspNetConventions.Configuration.Options;
using AspNetConventions.Core.Abstractions.Contracts;
using AspNetConventions.Core.Converters;
using AspNetConventions.Core.Enums;
using AspNetConventions.Core.Enums.Json;
using AspNetConventions.Mvc.NewtonsoftJson.Extensions;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Converters;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Policies;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Resolvers;
using Microsoft.AspNetCore.WebUtilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace AspNetConventions.Mvc.NewtonsoftJson.Serialization.Adapters
{
    /// <summary>
    /// An adapter that provides JSON serialization using Newtonsoft.Json.
    /// </summary>
    /// <remarks>
    /// This adapter implements <see cref="IJsonSerializerAdapter"/> to provide JSON serialization
    /// capabilities using the Newtonsoft.Json (<see cref="JsonConvert"/>) library. It reads the very
    /// same <see cref="JsonSerializationOptions"/> as the built-in System.Text.Json adapter, so
    /// switching serializers does not change the shape of the produced JSON.
    /// </remarks>
    public class NewtonsoftJsonAdapter : IJsonSerializerAdapter
    {
        // The default of MVC for Json.NET, used when the option is 0. With a higher one, such as the 64 of Json.NET,
        // MVC can answer a body that exceeds it with a 500 instead of a validation error.
        private const int DefaultMaxDepth = 32;

        // Bodies above this size, in bytes, are buffered in a temporary file, as MVC does
        private const int BufferThreshold = 30 * 1024;

        private static readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

        private readonly JsonSerializationOptions _options;
        private readonly Action<JsonSerializerSettings>? _configure;
        private JsonSerializerSettings? _jsonSerializerSettings;

        /// <summary>
        /// Initializes a new instance of the <see cref="NewtonsoftJsonAdapter"/> class.
        /// </summary>
        /// <param name="options">The JSON serialization options to use.</param>
        /// <param name="configure">An optional delegate to further configure <see cref="JsonSerializerSettings"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is <see langword="null"/>.</exception>
        public NewtonsoftJsonAdapter(
            JsonSerializationOptions options,
            Action<JsonSerializerSettings>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            _options = options;
            _configure = configure;
        }

        object IJsonSerializerAdapter.GetOptions()
        {
            return GetOptions();
        }

        /// <summary>
        /// Gets the configured <see cref="JsonSerializerSettings"/> instance.
        /// </summary>
        /// <returns>The configured <see cref="JsonSerializerSettings"/>.</returns>
        /// <remarks>
        /// This method caches the serializer settings after first creation for performance.
        /// </remarks>
        public JsonSerializerSettings GetOptions()
        {
            if (_jsonSerializerSettings != null)
            {
                return _jsonSerializerSettings;
            }

            var settings = CreateConventionSettings();

            // Serializer-specific escape hatch, applied last so it can override everything above.
            _configure?.Invoke(settings);

            _jsonSerializerSettings = settings;
            return _jsonSerializerSettings;
        }

        /// <summary>
        /// Gets the delegate passed to the constructor to configure <see cref="JsonSerializerSettings"/>.
        /// </summary>
        internal Action<JsonSerializerSettings>? Configure => _configure;

        /// <summary>
        /// Applies the conventions, then the configure delegate, to existing settings such as MVC's.
        /// </summary>
        /// <param name="target">The settings to update.</param>
        /// <remarks>
        /// The conventions are copied onto <paramref name="target"/> so that unrelated MVC defaults stay,
        /// then the configure delegate runs on <paramref name="target"/> itself, so every setting it
        /// changes reaches the target, not only the ones the conventions drive.
        /// </remarks>
        internal void ApplyTo(JsonSerializerSettings target)
        {
            ArgumentNullException.ThrowIfNull(target);

            target.ApplyFrom(CreateConventionSettings());
            _configure?.Invoke(target);

            // MVC reads and writes with the target, so its null and default handling is the one that counts
            if (target.ContractResolver is ConventionContractResolver resolver)
            {
                resolver.Settings = target;
            }
        }

        /// <summary>
        /// Creates the settings produced by the conventions alone, without the configure delegate.
        /// </summary>
        private JsonSerializerSettings CreateConventionSettings()
        {
            var namingStrategy = GetNamingStrategy();
            var (nullValueHandling, defaultValueHandling) = MapIgnoreCondition();

            var resolver = new ConventionContractResolver(
                _options.BuildTypeRules(),
                namingStrategy,
                _options.Hooks,
                _options.IgnoreCondition)
            {
                ConvertEnumKeys = _options.UseStringEnumConverter,
            };

            var settings = new JsonSerializerSettings
            {
                ContractResolver = resolver,
                NullValueHandling = nullValueHandling,
                DefaultValueHandling = defaultValueHandling,
                Formatting = _options.WriteIndented ? Formatting.Indented : Formatting.None,

                // Never null: Json.NET would read any depth, and a deeply nested body would overflow the stack
                MaxDepth = _options.MaxDepth > 0 ? _options.MaxDepth : DefaultMaxDepth
            };

            resolver.Settings = settings;

            ApplyNumberHandling(settings);

            // Metadata and validation errors are part of the response, so their keys always follow the
            // naming strategy, regardless of how ProcessDictionaryKeys is configured for other types.
            settings.Converters.Add(new MetadataJsonConverter(namingStrategy));
            settings.Converters.Add(new ValidationErrorsJsonConverter(namingStrategy));

            // Add string enum converter with naming strategy if enabled
            if (_options.UseStringEnumConverter)
            {
                settings.Converters.Add(new StringEnumConverter(namingStrategy, allowIntegerValues: true));
            }

            // Add custom converters from ConverterTypes
            foreach (var converter in _options.Converters)
            {
                if (converter is JsonConverter jsonConverter)
                {
                    settings.Converters.Add(jsonConverter);
                }
            }

            return settings;
        }

        string IJsonSerializerAdapter.Serialize<TValue>(TValue value)
        {
            return Serialize(value);
        }

        /// <summary>
        /// Serializes the specified value to a JSON string.
        /// </summary>
        /// <typeparam name="TValue">The type of value to serialize.</typeparam>
        /// <param name="value">The value to serialize.</param>
        /// <returns>A JSON string representation of the value.</returns>
        public string Serialize<TValue>(TValue value)
        {
            var settings = GetOptions();
            return JsonConvert.SerializeObject(value, settings);
        }

        ValueTask IJsonSerializerAdapter.SerializeAsync<TValue>(Stream stream, TValue value, CancellationToken cancellationToken)
        {
            return SerializeAsync(stream, value, cancellationToken);
        }

        /// <summary>
        /// Asynchronously serializes the specified value to a stream.
        /// </summary>
        /// <typeparam name="TValue">The type of value to serialize.</typeparam>
        /// <param name="stream">The stream to write the JSON to.</param>
        /// <param name="value">The value to serialize.</param>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
        /// <remarks>
        /// Json.NET has no asynchronous object graph writer: the graph is written synchronously into a
        /// buffer, which is then copied to <paramref name="stream"/>. Servers such as Kestrel reject
        /// synchronous writes to the response body.
        /// The stream is left open, since the caller owns it.
        /// </remarks>
        public async ValueTask SerializeAsync<TValue>(
            Stream stream,
            TValue value,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var serializer = JsonSerializer.Create(GetOptions());

            var buffer = new FileBufferingWriteStream();
            await using var _ = buffer.ConfigureAwait(false);

            var writer = new StreamWriter(buffer, _utf8NoBom, bufferSize: 1024, leaveOpen: true);
            await using (writer.ConfigureAwait(false))
            {
                using var jsonWriter = new JsonTextWriter(writer)
                {
                    CloseOutput = false,
                    Formatting = serializer.Formatting
                };

                serializer.Serialize(jsonWriter, value);

                await jsonWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            await buffer.DrainBufferAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        TValue? IJsonSerializerAdapter.Deserialize<TValue>(string json) where TValue : default
        {
            return Deserialize<TValue>(json);
        }

        /// <summary>
        /// Deserializes a JSON string to the specified type.
        /// </summary>
        /// <typeparam name="TValue">The type to deserialize the JSON into.</typeparam>
        /// <param name="json">The JSON string to deserialize.</param>
        /// <returns>The deserialized value, or <see langword="null"/> if deserialization fails.</returns>
        public TValue? Deserialize<TValue>(string json)
        {
            var settings = GetOptions();
            return JsonConvert.DeserializeObject<TValue>(json, settings);
        }

        ValueTask<TValue?> IJsonSerializerAdapter.DeserializeAsync<TValue>(Stream stream, CancellationToken cancellationToken) where TValue : default
        {
            return DeserializeAsync<TValue>(stream, cancellationToken);
        }

        /// <summary>
        /// Asynchronously deserializes the JSON content from the specified stream into an object of type TValue.
        /// </summary>
        /// <typeparam name="TValue">The type of the object to deserialize from the JSON content.</typeparam>
        /// <param name="stream">The stream containing the JSON data to deserialize. The stream must be readable and positioned at the start
        /// of the JSON content.</param>
        /// <param name="cancellationToken">A cancellation token that can be used to cancel the asynchronous operation.</param>
        /// <returns>A <see cref="ValueTask"/> that represents the asynchronous operation. The result contains the deserialized object of type
        /// TValue, or null if the JSON content is empty or cannot be deserialized to type TValue.</returns>
        /// <remarks>
        /// Json.NET reads synchronously, so the content is first read into a buffer. Servers such as Kestrel
        /// reject synchronous reads of the request body.
        /// The stream is left open, since the caller owns it.
        /// </remarks>
        public async ValueTask<TValue?> DeserializeAsync<TValue>(Stream stream, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var serializer = JsonSerializer.Create(GetOptions());

            var buffer = new FileBufferingReadStream(stream, BufferThreshold);
            await using var _ = buffer.ConfigureAwait(false);
            await buffer.DrainAsync(cancellationToken).ConfigureAwait(false);
            buffer.Position = 0;

            using var reader = new StreamReader(
                buffer,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                bufferSize: 1024,
                leaveOpen: true);

            using var jsonReader = new JsonTextReader(reader) { CloseInput = false };

            return serializer.Deserialize<TValue>(jsonReader);
        }

        /// <summary>
        /// Get the <see cref="NamingStrategy"/> from this configuration.
        /// </summary>
        private CustomNamingStrategy GetNamingStrategy()
        {
            // Use custom converter if provided
            if (_options.CaseConverter != null)
            {
                return CreateNamingStrategy(_options.CaseConverter);
            }

            // Map CasingStyle to a Json.NET naming strategy
            var defaultCaseConverter = CaseConverterFactory.CreateCamelCase();
            var caseConverter = _options.CaseStyle switch
            {
                CasingStyle.CamelCase => defaultCaseConverter,
                CasingStyle.SnakeCase => CaseConverterFactory.CreateSnakeCase(),
                CasingStyle.KebabCase => CaseConverterFactory.CreateKebabCase(),
                CasingStyle.PascalCase => CaseConverterFactory.CreatePascalCase(),
                _ => defaultCaseConverter
            };

            return CreateNamingStrategy(caseConverter);
        }

        private CustomNamingStrategy CreateNamingStrategy(ICaseConverter converter)
        {
            return new CustomNamingStrategy(converter)
            {
                // Mirrors DictionaryKeyPolicy on the System.Text.Json side.
                ProcessDictionaryKeys = !_options.PreserveDictionaryKeys,

                // Names pinned with [JsonProperty("...")] stay untouched, matching how
                // System.Text.Json honours [JsonPropertyName].
                OverrideSpecifiedNames = false
            };
        }

        /// <summary>
        /// Maps <see cref="IgnoreCondition"/> onto the two Json.NET settings that jointly express it.
        /// </summary>
        /// <remarks>
        /// Json.NET has no global "ignore every property" switch (System.Text.Json rejects
        /// <c>JsonIgnoreCondition.Always</c> as a default too), so <see cref="IgnoreCondition.Always"/>
        /// degrades to ignoring nulls and defaults. Use <c>ConfigureTypes</c> to drop specific
        /// properties or types outright.
        /// </remarks>
        private (NullValueHandling Null, DefaultValueHandling Default) MapIgnoreCondition()
        {
            return _options.IgnoreCondition switch
            {
                IgnoreCondition.Never => (NullValueHandling.Include, DefaultValueHandling.Include),
                IgnoreCondition.WhenWritingNull => (NullValueHandling.Ignore, DefaultValueHandling.Include),
                IgnoreCondition.WhenWritingDefault => (NullValueHandling.Ignore, DefaultValueHandling.Ignore),
                IgnoreCondition.Always => (NullValueHandling.Ignore, DefaultValueHandling.Ignore),
                _ => (NullValueHandling.Include, DefaultValueHandling.Include)
            };
        }

        /// <summary>
        /// Applies <see cref="NumberHandling"/> to the settings.
        /// </summary>
        /// <remarks>
        /// <c>AllowReadingFromString</c> needs no configuration: Json.NET already coerces numeric
        /// strings back to numbers. <c>WriteAsString</c> is supplied by
        /// <see cref="NumberAsStringConverter"/>. NaN and Infinity are always written as strings, as
        /// <c>AllowNamedFloatingPointLiterals</c> does in System.Text.Json: without quotes the JSON is not valid.
        /// </remarks>
        private void ApplyNumberHandling(JsonSerializerSettings settings)
        {
            settings.FloatFormatHandling = FloatFormatHandling.String;

            if (_options.NumberHandling.HasFlag(NumberHandling.WriteAsString))
            {
                settings.Converters.Add(new NumberAsStringConverter());
            }
        }
    }
}
