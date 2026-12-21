using AspNetConventions.Configuration.Options;
using AspNetConventions.Core.Enums;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Adapters;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Resolvers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Xunit;

namespace AspNetConventions.Mvc.NewtonsoftJson.Tests.Extensions;

public class AspNetConventionsNewtonsoftJsonExtensionsTests
{
    private static ServiceProvider BuildProvider(
        Action<AspNetConventionOptions>? configureConventions = null,
        Action<JsonSerializerSettings>? configureSettings = null)
    {
        var services = new ServiceCollection();

        services
            .AddControllers()
            .AddAspNetConventions(configureConventions)
            .AddNewtonsoftJsonConventions(configureSettings);

        return services.BuildServiceProvider();
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_ReplacesTheConfiguredSerializerAdapter()
    {
        using var provider = BuildProvider();
        var options = provider.GetRequiredService<IOptions<AspNetConventionOptions>>().Value;

        Assert.IsType<NewtonsoftJsonAdapter>(options.Json.GetSerializerAdapter());
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_AppliesConventionContractResolverToMvc()
    {
        using var provider = BuildProvider();
        var mvcJsonOptions = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value;

        Assert.IsType<ConventionContractResolver>(mvcJsonOptions.SerializerSettings.ContractResolver);
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_MvcSettings_HonourConfiguredCasing()
    {
        using var provider = BuildProvider(options => options.Json.CaseStyle = CasingStyle.SnakeCase);
        var mvcJsonOptions = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value;

        var json = JsonConvert.SerializeObject(
            new SampleResponse { FirstName = "John" },
            mvcJsonOptions.SerializerSettings);

        Assert.Contains("\"first_name\"", json);
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_ConfigureDelegate_ReachesMvcSettings()
    {
        using var provider = BuildProvider(
            configureSettings: settings => settings.Formatting = Formatting.Indented);

        var mvcJsonOptions = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value;

        Assert.Equal(Formatting.Indented, mvcJsonOptions.SerializerSettings.Formatting);
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_ConfigureDelegate_SettingsOutsideConventions_ReachMvcAndAdapter()
    {
        using var provider = BuildProvider(configureSettings: settings =>
        {
            settings.DateFormatString = "yyyy-MM-dd";
            settings.ReferenceLoopHandling = ReferenceLoopHandling.Ignore;
        });

        var mvcSettings = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value.SerializerSettings;
        var adapterSettings = GetAdapterSettings(provider);

        Assert.Equal("yyyy-MM-dd", mvcSettings.DateFormatString);
        Assert.Equal(ReferenceLoopHandling.Ignore, mvcSettings.ReferenceLoopHandling);
        Assert.Equal("yyyy-MM-dd", adapterSettings.DateFormatString);
        Assert.Equal(ReferenceLoopHandling.Ignore, adapterSettings.ReferenceLoopHandling);
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_ConfigureDelegate_ConverterIsAddedToMvcOnce()
    {
        var converter = new Newtonsoft.Json.Converters.IsoDateTimeConverter();
        using var provider = BuildProvider(configureSettings: settings => settings.Converters.Add(converter));

        var mvcSettings = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value.SerializerSettings;

        var count = 0;
        foreach (var registered in mvcSettings.Converters)
        {
            if (ReferenceEquals(registered, converter))
            {
                count++;
            }
        }

        Assert.Equal(1, count);
    }

    [Fact]
    public void ConfigureAdapter_InAddAspNetConventions_ReachesMvcAndAdapter()
    {
        using var provider = BuildProvider(options =>
            options.Json.ConfigureAdapter<NewtonsoftJsonAdapter, JsonSerializerSettings>(settings =>
                settings.DateFormatString = "yyyy-MM-dd"));

        var mvcSettings = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value.SerializerSettings;

        Assert.Equal("yyyy-MM-dd", mvcSettings.DateFormatString);
        Assert.Equal("yyyy-MM-dd", GetAdapterSettings(provider).DateFormatString);
    }

    [Fact]
    public void ConfigureAdapter_AndConfigureDelegate_BothRun_AddNewtonsoftJsonConventionsDelegateLast()
    {
        using var provider = BuildProvider(
            options => options.Json.ConfigureAdapter<NewtonsoftJsonAdapter, JsonSerializerSettings>(settings =>
            {
                settings.DateFormatString = "yyyy-MM-dd";
                settings.ReferenceLoopHandling = ReferenceLoopHandling.Ignore;
            }),
            settings => settings.DateFormatString = "dd/MM/yyyy");

        var mvcSettings = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value.SerializerSettings;

        Assert.Equal("dd/MM/yyyy", mvcSettings.DateFormatString);
        Assert.Equal(ReferenceLoopHandling.Ignore, mvcSettings.ReferenceLoopHandling);
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_JsonDisabled_LeavesMvcSettingsUntouched()
    {
        using var provider = BuildProvider(options => options.Json.IsEnabled = false);
        var mvcJsonOptions = provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value;

        Assert.IsNotType<ConventionContractResolver>(mvcJsonOptions.SerializerSettings.ContractResolver);
    }

    [Fact]
    public void AddNewtonsoftJsonConventions_LeavesSystemTextJsonMvcOptionsAlone()
    {
        using var provider = BuildProvider(options => options.Json.CaseStyle = CasingStyle.SnakeCase);

        // The core AddMvcJsonOptions only applies when the adapter yields JsonSerializerOptions,
        // so the System.Text.Json path must keep its framework defaults.
        var systemTextJsonOptions = provider.GetRequiredService<IOptions<JsonOptions>>().Value;

        Assert.Equal(
            System.Text.Json.JsonNamingPolicy.CamelCase,
            systemTextJsonOptions.JsonSerializerOptions.PropertyNamingPolicy);
    }

    private static JsonSerializerSettings GetAdapterSettings(ServiceProvider provider)
    {
        var options = provider.GetRequiredService<IOptions<AspNetConventionOptions>>().Value;
        return (JsonSerializerSettings)options.Json.GetSerializerOptions();
    }

    private sealed class SampleResponse
    {
        public string FirstName { get; set; } = "";
    }
}
