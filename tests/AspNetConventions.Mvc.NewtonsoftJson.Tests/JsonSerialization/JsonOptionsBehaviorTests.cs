using System.ComponentModel;
using System.Text;
using AspNetConventions.Configuration.Options;
using AspNetConventions.Core.Enums;
using AspNetConventions.Core.Enums.Json;
using AspNetConventions.Http.Models;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Adapters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Xunit;

namespace AspNetConventions.Mvc.NewtonsoftJson.Tests.JsonSerialization;

/// <summary>
/// How the global options, the hooks and the type rules work together.
/// </summary>
public class JsonOptionsBehaviorTests
{
    public class Account
    {
        public string? Nickname { get; set; }

        public string Password { get; set; } = "the-password";

        public int Visits { get; set; }
    }

    public class Conditional
    {
        public string Secret { get; set; } = "the-secret";

        public bool ShouldSerializeSecret() => false;
    }

    public class Preferences
    {
        public int PageSize { get; set; } = 20;

        public string? Theme { get; set; } = "dark";

        public int? Limit { get; set; } = 10;
    }

    public class NativeSettings
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Include)]
        public string? Shown { get; set; }

        [DefaultValue(5)]
        public long Five { get; set; } = 5;

        [DefaultValue(5)]
        public long Zero { get; set; }
    }

    [JsonObject(ItemNullValueHandling = NullValueHandling.Include)]
    public class NativeTypeSettings
    {
        public string? Shown { get; set; }
    }

    public class Measures
    {
        public double A { get; set; } = double.NaN;

        public double B { get; set; } = double.PositiveInfinity;

        public float C { get; set; } = float.NegativeInfinity;

        public double? D { get; set; } = double.NaN;
    }

    public record Person(string? Name, int Age);

    private static NewtonsoftJsonAdapter CreateAdapter(
        Action<JsonSerializationOptions> configure,
        Action<JsonSerializerSettings>? settings = null)
    {
        var options = new JsonSerializationOptions();
        configure(options);
        return new NewtonsoftJsonAdapter(options, settings);
    }

    private static string Serialize(object value, Action<JsonSerializationOptions> configure)
        => CreateAdapter(configure).Serialize(value);

    private static JsonSerializerSettings GetMvcSettings(
        Action<JsonSerializationOptions> json,
        Action<JsonSerializerSettings>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers()
            .AddAspNetConventions(options => json(options.Json))
            .AddNewtonsoftJsonConventions(configure);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value.SerializerSettings;
    }

    [Fact]
    public void IgnoreType_DoesNotCancelAnIgnoredProperty()
    {
        var byRule = Serialize(new Account(), o => o.ConfigureTypes = cfg => cfg
            .IgnoreType<string>(IgnoreCondition.WhenWritingNull)
            .Type<Account>(t => t.Property(x => x.Password).Ignore()));
        var byName = Serialize(new Account(), o => o.ConfigureTypes = cfg => cfg
            .IgnoreType<string>(IgnoreCondition.WhenWritingNull)
            .IgnorePropertyName("Password"));

        Assert.Equal("{\"visits\":0}", byRule);
        Assert.Equal("{\"visits\":0}", byName);
    }

    [Fact]
    public void IgnoreType_KeepsTheNameOrderAndHooksOfTheProperty()
    {
        var json = Serialize(new Account { Nickname = "nick" }, o =>
        {
            o.ConfigureTypes = cfg => cfg
                .IgnoreType<string>(IgnoreCondition.WhenWritingNull)
                .Type<Account>(t => t.Property(x => x.Nickname).Name("alias").Order(5));
            o.Hooks.ShouldSerializeProperty = (_, _, name, _) => name != nameof(Account.Password);
        });

        Assert.Equal("{\"visits\":0,\"alias\":\"nick\"}", json);
    }

    [Fact]
    public void IgnoreType_StillOverridesTheOtherConditionsOfTheProperty()
        => Assert.Equal("{\"visits\":0}", Serialize(new Account(), o => o.ConfigureTypes = cfg => cfg
            .IgnoreType<string>()
            .Type<Account>(t => t.Property(x => x.Password).Ignore(IgnoreCondition.Never))));

    [Theory]
    [InlineData(IgnoreCondition.Never, "{\"nickname\":null,\"password\":\"the-password\",\"visits\":0}")]
    [InlineData(IgnoreCondition.WhenWritingNull, "{\"password\":\"the-password\",\"visits\":0}")]
    [InlineData(IgnoreCondition.WhenWritingDefault, "{\"password\":\"the-password\"}")]
    [InlineData(IgnoreCondition.Always, "{\"password\":\"the-password\"}")]
    public void GlobalIgnoreCondition_IsAppliedWithAndWithoutTheHook(IgnoreCondition condition, string expected)
    {
        Assert.Equal(expected, Serialize(new Account(), o => o.IgnoreCondition = condition));
        Assert.Equal(expected, Serialize(new Account(), o =>
        {
            o.IgnoreCondition = condition;
            o.Hooks.ShouldSerializeProperty = (_, _, _, _) => true;
        }));
        Assert.Equal(expected, JsonConvert.SerializeObject(new Account(), GetMvcSettings(o => o.IgnoreCondition = condition)));
    }

    [Fact]
    public void ShouldSerializeMethod_IsAppliedWithTheHook()
        => Assert.Equal("{}", Serialize(new Conditional(), o => o.Hooks.ShouldSerializeProperty = (_, _, _, _) => true));

    [Theory]
    [InlineData(IgnoreCondition.WhenWritingNull)]
    [InlineData(IgnoreCondition.WhenWritingDefault)]
    [InlineData(IgnoreCondition.Always)]
    public void GlobalIgnoreCondition_DoesNotDropValuesWhenReading(IgnoreCondition condition)
    {
        const string json = "{\"pageSize\":0,\"theme\":null,\"limit\":null}";

        var fromAdapter = CreateAdapter(o => o.IgnoreCondition = condition).Deserialize<Preferences>(json)!;
        var fromMvc = JsonConvert.DeserializeObject<Preferences>(json, GetMvcSettings(o => o.IgnoreCondition = condition))!;

        foreach (var result in new[] { fromAdapter, fromMvc })
        {
            Assert.Equal(0, result.PageSize);
            Assert.Null(result.Theme);
            Assert.Null(result.Limit);
        }
    }

    [Theory]
    [InlineData(IgnoreCondition.WhenWritingNull)]
    [InlineData(IgnoreCondition.WhenWritingDefault)]
    public void NullForANonNullableProperty_IsStillAccepted(IgnoreCondition condition)
        => Assert.Equal(20, CreateAdapter(o => o.IgnoreCondition = condition)
            .Deserialize<Preferences>("{\"pageSize\":null}")!.PageSize);

    [Fact]
    public void Records_AreReadAndWritten()
    {
        var adapter = CreateAdapter(o => o.IgnoreCondition = IgnoreCondition.WhenWritingDefault);

        Assert.Equal("{}", adapter.Serialize(new Person(null, 0)));
        Assert.Equal(new Person(null, 0), adapter.Deserialize<Person>("{\"name\":null,\"age\":0}"));
        Assert.Equal(new Person("a", 1), adapter.Deserialize<Person>("{\"name\":\"a\",\"age\":1}"));
    }

    [Fact]
    public void JsonNetAttributes_KeepTheirMeaning()
    {
        var adapter = CreateAdapter(o => o.IgnoreCondition = IgnoreCondition.WhenWritingDefault);

        Assert.Equal("{\"zero\":0}", adapter.Serialize(new NativeSettings()).Replace("\"shown\":null,", "", StringComparison.Ordinal));
        Assert.Equal("{\"shown\":null}", Serialize(new NativeTypeSettings(), o => o.IgnoreCondition = IgnoreCondition.WhenWritingNull));
        Assert.Contains("\"shown\":null", Serialize(new NativeSettings(), o => o.IgnoreCondition = IgnoreCondition.WhenWritingNull), StringComparison.Ordinal);
    }

    [Fact]
    public void ConfigureDelegate_CanStillChangeTheNullHandling()
    {
        Action<JsonSerializerSettings> include = s => s.NullValueHandling = NullValueHandling.Include;
        Action<JsonSerializationOptions> json = o => o.IgnoreCondition = IgnoreCondition.WhenWritingNull;

        Assert.Contains("\"nickname\":null", CreateAdapter(json, include).Serialize(new Account()), StringComparison.Ordinal);
        Assert.Contains("\"nickname\":null", JsonConvert.SerializeObject(new Account(), GetMvcSettings(json, include)), StringComparison.Ordinal);

        // Set by the application itself, it keeps the meaning it has in Json.NET
        var native = CreateAdapter(_ => { }, s => s.NullValueHandling = NullValueHandling.Ignore);
        Assert.Equal("dark", native.Deserialize<Preferences>("{\"theme\":null}")!.Theme);
    }

    [Theory]
    [InlineData(NumberHandling.WriteAsString)]
    [InlineData(NumberHandling.WriteAsString | NumberHandling.AllowReadingFromString)]
    [InlineData(NumberHandling.WriteAsString | NumberHandling.AllowNamedFloatingPointLiterals)]
    public void WriteAsString_CanBeCombined(NumberHandling handling)
        => Assert.Contains("\"visits\":\"0\"", Serialize(new Account(), o => o.NumberHandling = handling), StringComparison.Ordinal);

    [Theory]
    [InlineData(NumberHandling.AllowNamedFloatingPointLiterals)]
    [InlineData(NumberHandling.AllowNamedFloatingPointLiterals | NumberHandling.AllowReadingFromString)]
    [InlineData(NumberHandling.AllowNamedFloatingPointLiterals | NumberHandling.WriteAsString)]
    public void NamedFloatingPointLiterals_AreValidJsonAndCanBeReadBack(NumberHandling handling)
    {
        const string expected = "{\"a\":\"NaN\",\"b\":\"Infinity\",\"c\":\"-Infinity\",\"d\":\"NaN\"}";
        var options = new JsonSerializationOptions { NumberHandling = handling };
        var adapter = new NewtonsoftJsonAdapter(options);

        Assert.Equal(expected, adapter.Serialize(new Measures()));
        Assert.Equal(expected, JsonConvert.SerializeObject(new Measures(), GetMvcSettings(o => o.NumberHandling = handling)));

        // The same as with System.Text.Json
        Assert.Equal(expected, new AspNetConventions.Serialization.Adapters.SystemTextJsonAdapter(options).Serialize(new Measures()));

        var result = adapter.Deserialize<Measures>(expected.Replace("\"d\":\"NaN\"", "\"d\":\"Infinity\"", StringComparison.Ordinal))!;
        Assert.Equal(double.NaN, result.A);
        Assert.Equal(double.PositiveInfinity, result.B);
        Assert.Equal(float.NegativeInfinity, result.C);
        Assert.Equal(double.PositiveInfinity, result.D);
    }

    [Theory]
    [InlineData(-1, "{\"visits\":0,\"nickname\":null,\"password\":\"the-password\"}")]
    [InlineData(0, "{\"nickname\":null,\"password\":\"the-password\",\"visits\":0}")]
    [InlineData(1, "{\"nickname\":null,\"password\":\"the-password\",\"visits\":0}")]
    public void Order_IsRelativeToTheUnorderedProperties(int order, string expected)
        => Assert.Equal(expected, Serialize(new Account(), o => o.ConfigureTypes = cfg => cfg
            .Type<Account>(t => t.Property(x => x.Visits).Order(order))));

    [Theory]
    [InlineData(CasingStyle.CamelCase)]
    [InlineData(CasingStyle.SnakeCase)]
    [InlineData(CasingStyle.KebabCase)]
    [InlineData(CasingStyle.PascalCase)]
    public void Metadata_CanBeReadBack(CasingStyle style)
    {
        var adapter = CreateAdapter(o => o.CaseStyle = style);
        var metadata = new Metadata
        {
            [Metadata.RequestTypeKey] = "GET",
            [Metadata.TraceIdKey] = "id",
            [Metadata.ExceptionKey] = null,
            ["custom"] = 1,
        };

        var result = adapter.Deserialize<Metadata>(adapter.Serialize(metadata))!;

        Assert.Equal("GET", result[Metadata.RequestTypeKey]);
        Assert.Equal("id", result[Metadata.TraceIdKey]);
        Assert.Equal(metadata.Count, result.Count);
    }

    [Fact]
    public void DictionaryKeys_CanBeWrittenUnchanged()
    {
        var adapter = CreateAdapter(_ => { }, settings =>
            ((DefaultContractResolver)settings.ContractResolver!).NamingStrategy!.ProcessDictionaryKeys = false);
        var value = new Dictionary<string, int> { ["a_b"] = 1, ["aB"] = 2, ["A-b"] = 3 };

        Assert.Equal("{\"a_b\":1,\"aB\":2,\"A-b\":3}", adapter.Serialize(value));
        Assert.Equal(
            "{\"traceId\":\"id\",\"customKey\":1}",
            adapter.Serialize(new Metadata { [Metadata.TraceIdKey] = "id", ["CustomKey"] = 1 }));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(200_000)]
    public async Task Adapter_ReadsAndWritesKestrelBodies(int length)
    {
        var adapter = CreateAdapter(_ => { });
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        await using var app = builder.Build();
        app.MapPost("/echo", async (HttpContext context) =>
        {
            var account = await adapter.DeserializeAsync<Account>(context.Request.Body, context.RequestAborted);
            await adapter.SerializeAsync(context.Response.Body, account, context.RequestAborted);
        });
        await app.StartAsync(TestContext.Current.CancellationToken);

        var json = adapter.Serialize(new Account { Nickname = new string('é', length) });
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri("echo", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(StatusCodes.Status200OK, (int)response.StatusCode);
        Assert.Equal(json, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
