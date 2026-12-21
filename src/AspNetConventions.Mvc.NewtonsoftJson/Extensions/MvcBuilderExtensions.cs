using AspNetConventions.Configuration.Options;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Adapters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;

namespace AspNetConventions.Mvc.NewtonsoftJson.Extensions
{
    /// <summary>
    /// Provides extension methods for wiring the Newtonsoft.Json adapter into MVC's
    /// Json.NET serializer settings.
    /// </summary>
    internal static class MvcBuilderExtensions
    {
        /// <summary>
        /// Configures MVC to use Json.NET serializer settings based on application conventions.
        /// </summary>
        /// <remarks>
        /// The settings are produced by the <c>NewtonsoftJsonAdapter</c> registered on
        /// <see cref="JsonSerializationOptions"/>. When a different adapter is configured — for
        /// instance the built-in System.Text.Json one — this configuration step is skipped, so the
        /// two packages can never fight over the same options.
        /// </remarks>
        /// <param name="builder">The <see cref="IMvcBuilder"/> to configure.</param>
        /// <returns>The same <see cref="IMvcBuilder"/> instance so that additional calls can be chained.</returns>
        internal static IMvcBuilder AddNewtonsoftJsonOptions(this IMvcBuilder builder)
        {
            // Configure MVC Json.NET options
            builder.Services.AddSingleton<IConfigureOptions<MvcNewtonsoftJsonOptions>>(serviceProvider =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<AspNetConventionOptions>>().Value;

                return new ConfigureOptions<MvcNewtonsoftJsonOptions>(jsonOptions =>
                {
                    // Get and validate json options
                    if (!options.Json.IsEnabled)
                    {
                        return;
                    }

                    // Apply the conventions and the configure delegate to MVC's own settings,
                    // so every setting the delegate changes reaches MVC, not only the conventions.
                    if (options.Json.GetSerializerAdapter() is NewtonsoftJsonAdapter adapter)
                    {
                        adapter.ApplyTo(jsonOptions.SerializerSettings);
                    }
                    else if (options.Json.GetSerializerOptions() is JsonSerializerSettings serializerSettings)
                    {
                        // A custom adapter built on Json.NET: copy what the conventions drive
                        jsonOptions.SerializerSettings.ApplyFrom(serializerSettings);
                    }
                });
            });

            return builder;
        }
    }
}
