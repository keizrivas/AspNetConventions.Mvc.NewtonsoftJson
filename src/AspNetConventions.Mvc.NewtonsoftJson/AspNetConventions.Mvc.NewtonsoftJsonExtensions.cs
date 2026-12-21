using System;
using AspNetConventions.Configuration.Options;
using AspNetConventions.Mvc.NewtonsoftJson.Extensions;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Adapters;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;

namespace AspNetConventions.Mvc.NewtonsoftJson
{
    /// <summary>
    /// Provides extension methods for serializing AspNetConventions responses with Newtonsoft.Json
    /// instead of the built-in System.Text.Json serializer.
    /// </summary>
    /// <remarks>
    /// The adapter reads the same <see cref="JsonSerializationOptions"/> as the default serializer,
    /// so casing, property ordering, ignore conditions, custom converters and serialization hooks all
    /// keep behaving the same — only the engine underneath changes.
    /// </remarks>
    public static class AspNetConventionsNewtonsoftJsonExtensions
    {
        /// <summary>
        /// Replaces the JSON serializer used by AspNetConventions and MVC with Newtonsoft.Json.
        /// </summary>
        /// <param name="builder">The <see cref="IMvcBuilder"/> to configure.</param>
        /// <param name="configure">
        /// An optional action to configure the underlying <see cref="JsonSerializerSettings"/>. It runs
        /// last, after every convention has been applied, so it can override any of them.
        /// If <c>options.Json.ConfigureAdapter&lt;NewtonsoftJsonAdapter, JsonSerializerSettings&gt;</c> was
        /// also called in <c>AddAspNetConventions</c>, that delegate runs first and this one after it.
        /// </param>
        /// <returns>The same <see cref="IMvcBuilder"/> instance so that additional calls can be chained.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is null.</exception>
        public static IMvcBuilder AddNewtonsoftJsonConventions(
            this IMvcBuilder builder,
            Action<JsonSerializerSettings>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(builder);

            // Swap the adapter used across the AspNetConventions pipeline.
            // Registered after the caller's own AddAspNetConventions configuration, so it always wins.
            builder.Services.Configure<AspNetConventionOptions>(options =>
            {
                // Keep a delegate already given through ConfigureAdapter, then run this one after it
                var configured = options.Json.GetSerializerAdapter() as NewtonsoftJsonAdapter;
                var combined = configured?.Configure + configure;

                options.Json.ConfigureAdapter<NewtonsoftJsonAdapter, JsonSerializerSettings>(combined);
            });

            // Swap MVC's input/output formatters over to Json.NET.
            builder.AddNewtonsoftJson();

            // Project the adapter's settings onto MvcNewtonsoftJsonOptions.
            builder.AddNewtonsoftJsonOptions();

            return builder;
        }
    }
}
