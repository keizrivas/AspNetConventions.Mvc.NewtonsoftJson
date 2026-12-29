using System.Net;
using System.Text;
using AspNetConventions.Configuration.Options;
using AspNetConventions.Mvc.NewtonsoftJson.Serialization.Adapters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Xunit;

namespace AspNetConventions.Mvc.NewtonsoftJson.Tests.JsonSerialization;

public sealed class Node
{
    public Node? Next { get; set; }
}

[ApiController]
[Route("depth-probe")]
public sealed class DepthProbeController : ControllerBase
{
    [HttpPost]
    public IActionResult Post(Node node) => Ok(node.Next != null);
}

/// <summary>
/// Without a depth limit, a deeply nested request body overflows the stack and stops the process.
/// </summary>
public class MaxDepthTests
{
    // Deeper than any limit used here, but not enough to overflow the stack of the test process
    private static string Nested(int depth)
        => new StringBuilder().Insert(0, "{\"next\":", depth).Append("null").Append('}', depth).ToString();

    private static JsonSerializerSettings GetMvcSettings(
        Action<JsonSerializationOptions>? json = null,
        Action<JsonSerializerSettings>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers()
            .AddAspNetConventions(options => json?.Invoke(options.Json))
            .AddNewtonsoftJsonConventions(configure);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MvcNewtonsoftJsonOptions>>().Value.SerializerSettings;
    }

    [Theory]
    [InlineData(0, 32)]
    [InlineData(-1, 32)]
    [InlineData(10, 10)]
    public void MaxDepth_IsAlwaysLimited(int configured, int expected)
    {
        Assert.Equal(expected, new NewtonsoftJsonAdapter(new JsonSerializationOptions { MaxDepth = configured }).GetOptions().MaxDepth);
        Assert.Equal(expected, GetMvcSettings(json => json.MaxDepth = configured).MaxDepth);
    }

    [Fact]
    public void DeeplyNestedJson_IsRejected()
    {
        var adapter = new NewtonsoftJsonAdapter(new JsonSerializationOptions());

        Assert.NotNull(adapter.Deserialize<Node>(Nested(30)));
        Assert.Throws<JsonReaderException>(() => adapter.Deserialize<Node>(Nested(200)));
        Assert.Throws<JsonReaderException>(() => JsonConvert.DeserializeObject<Node>(Nested(200), GetMvcSettings()));
    }

    [Theory]
    [InlineData(20, HttpStatusCode.OK)]
    [InlineData(200, HttpStatusCode.BadRequest)]
    public async Task DeeplyNestedBody_IsABadRequest(int depth, HttpStatusCode expected)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(MaxDepthTests).Assembly)
            .AddAspNetConventions()
            .AddNewtonsoftJsonConventions();

        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync(TestContext.Current.CancellationToken);

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        using var content = new StringContent(Nested(depth), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri("depth-probe", UriKind.Relative), content, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public void ConfigureDelegate_CanStillChangeTheLimit()
        => Assert.Equal(128, GetMvcSettings(configure: settings => settings.MaxDepth = 128).MaxDepth);
}
