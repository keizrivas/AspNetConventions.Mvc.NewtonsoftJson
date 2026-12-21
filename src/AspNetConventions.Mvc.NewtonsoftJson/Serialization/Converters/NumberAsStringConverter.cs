using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;

namespace AspNetConventions.Mvc.NewtonsoftJson.Serialization.Converters
{
    /// <summary>
    /// Writes numeric values as JSON strings, mirroring
    /// <c>NumberHandling.WriteAsString</c> from the System.Text.Json adapter.
    /// </summary>
    /// <remarks>
    /// Json.NET has no global equivalent of <c>JsonNumberHandling.WriteAsString</c>, so the behaviour
    /// is supplied by this converter. Reading is left to the default Json.NET pipeline, which already
    /// coerces numeric strings back to numbers.
    /// </remarks>
    internal sealed class NumberAsStringConverter : JsonConverter
    {
        private static readonly HashSet<Type> _numericTypes =
        [
            typeof(byte), typeof(sbyte),
            typeof(short), typeof(ushort),
            typeof(int), typeof(uint),
            typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(decimal)
        ];

        /// <inheritdoc />
        public override bool CanRead => false;

        /// <inheritdoc />
        public override bool CanConvert(Type objectType)
        {
            ArgumentNullException.ThrowIfNull(objectType);
            return _numericTypes.Contains(Nullable.GetUnderlyingType(objectType) ?? objectType);
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            ArgumentNullException.ThrowIfNull(writer);

            if (value is null)
            {
                writer.WriteNull();
                return;
            }

            writer.WriteValue(Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        /// <inheritdoc />
        public override object? ReadJson(
            JsonReader reader,
            Type objectType,
            object? existingValue,
            JsonSerializer serializer)
        {
            // CanRead is false, so Json.NET never routes reads here.
            throw new NotSupportedException(
                $"{nameof(NumberAsStringConverter)} is write-only; reading is handled by the default Json.NET pipeline.");
        }
    }
}
