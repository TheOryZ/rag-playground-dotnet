using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Tests.Fakes;
using RagPlayground.Core.Routing;
using RagPlayground.Web;

namespace RagPlayground.Tests.Web;

public sealed class FakeQuestionService : IQuestionService
{
    public string? LastQuestion { get; private set; }
    public int Calls { get; private set; }
    public Exception? Throw { get; set; }
    public Answer Next { get; set; } = new("Collect parcels at the depot desk.", ["customer/parcel-locker-guide.pdf"], true, "en",
        new RoutingDecision(ModelTarget.Hosted, "AGENT_HOSTED"), ["[tool] GetSalesTotal(2026-03-01, 2026-03-31)"]);

    public Task<Answer> AskAsync(string question, CancellationToken ct)
    {
        LastQuestion = question;
        Calls++;
        if (Throw is not null) throw Throw;
        return Task.FromResult(Next);
    }
}

public sealed class WebFactory : WebApplicationFactory<Program>
{
    public FakeQuestionService Questions { get; } = new();
    public InMemoryChunkStore Chunks { get; } = new();
    public string? AdminPassword { get; init; }
    public long? MaxUploadBytes { get; init; }
    public int? AskPerMinute { get; init; }
    public string UploadsRoot { get; } = Path.Combine(Path.GetTempPath(), "rag-web-" + Guid.NewGuid().ToString("N"));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { try { Directory.Delete(UploadsRoot, true); } catch { /* best effort */ } }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var values = new Dictionary<string, string?> { ["Database:ConnectionString"] = "Server=unused;Database=unused" };
            if (AdminPassword is not null) values["Admin:Password"] = AdminPassword;
            values["Web:UploadsRoot"] = UploadsRoot;
            if (MaxUploadBytes is not null) values["Web:MaxUploadBytes"] = MaxUploadBytes.Value.ToString();
            if (AskPerMinute is not null) values["Web:AskPerMinute"] = AskPerMinute.Value.ToString();
            config.AddInMemoryCollection(values);
        });
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IQuestionService>();
            services.AddSingleton<IQuestionService>(Questions);
            // Gerçek SQL ve Ollama yerine bellek içi depo ve sahte embedding: inceleme hizmeti gerçek, alım hedefi sahte.
            services.RemoveAll<IngestionService>();
            services.AddSingleton(new IngestionService(Chunks, new FakeEmbeddingGenerator(),
                extractors: [new DocxExtractor(), new PdfExtractor()]));
        });
    }
}

internal static class ServiceCollectionTestExtensions
{
    public static void RemoveAll<T>(this IServiceCollection services)
    {
        foreach (var d in services.Where(d => d.ServiceType == typeof(T)).ToList()) services.Remove(d);
    }
}

public sealed class ChatEndpointTests : IClassFixture<WebFactory>
{
    private readonly WebFactory _factory;
    public ChatEndpointTests(WebFactory factory) => _factory = factory;

    [Fact]
    public async Task Ask_ReturnsAnswerSourcesRouteAndToolLines()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/ask", new { question = "Where can I collect my parcel?" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Collect parcels at the depot desk.", json.GetProperty("answer").GetString());
        Assert.True(json.GetProperty("grounded").GetBoolean());
        Assert.Equal("customer/parcel-locker-guide.pdf", json.GetProperty("sources")[0].GetString());
        Assert.Equal("hosted: AGENT_HOSTED", json.GetProperty("route").GetString());
        Assert.StartsWith("[tool] GetSalesTotal", json.GetProperty("toolLines")[0].GetString());
        Assert.Equal("Where can I collect my parcel?", _factory.Questions.LastQuestion);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Ask_BlankQuestion_Is400(string question)
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/ask", new { question });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ask_MissingBody_Is400()
    {
        var response = await _factory.CreateClient().PostAsync("/api/ask", new StringContent("", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ask_VeryLongQuestion_Is400()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/ask", new { question = new string('a', 5000) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ask_WhenTheServiceFails_ReturnsAGenericError_NotTheException()
    {
        using var factory = new WebFactory();
        factory.Questions.Throw = new InvalidOperationException("Server=secret-host;Password=hunter2");
        var response = await factory.CreateClient().PostAsJsonAsync("/api/ask", new { question = "hello?" });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("hunter2", body);
        Assert.DoesNotContain("secret-host", body);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("192.168.1.20:5088")]
    public async Task ForeignHost_Is400(string host)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = host;
        var response = await client.PostAsJsonAsync("/api/ask", new { question = "hello?" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1:5088")]
    public async Task LoopbackHost_IsAccepted(string host)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Host = host;
        var response = await client.PostAsJsonAsync("/api/ask", new { question = "hello?" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task RootPage_ServesChatHtml_WithStrictSecurityHeaders()
    {
        var response = await _factory.CreateClient().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("text/html", response.Content.Headers.ContentType!.ToString());
        Assert.Contains("id=\"question\"", await response.Content.ReadAsStringAsync());
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Theory]
    [InlineData("http://127.0.0.1:5088")]
    [InlineData("http://localhost:5088;http://[::1]:5088")]
    public void ResolveUrls_AcceptsLoopbackOnly(string urls)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Web:Urls"] = urls }).Build();
        Assert.NotEmpty(WebSettings.ResolveUrls(config));
    }

    [Theory]
    [InlineData("http://0.0.0.0:5088")]
    [InlineData("http://*:5088")]
    [InlineData("http://+:5088")]
    [InlineData("http://192.168.1.20:5088")]
    [InlineData("http://127.0.0.1:5088;http://0.0.0.0:5089")]
    public void ResolveUrls_RefusesAnythingThatIsNotLoopback(string urls)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Web:Urls"] = urls }).Build();
        Assert.Throws<InvalidOperationException>(() => WebSettings.ResolveUrls(config));
    }

    [Fact]
    public void ResolveUrls_DefaultsToLoopback5088()
    {
        var urls = WebSettings.ResolveUrls(new ConfigurationBuilder().Build());
        Assert.Equal(["http://127.0.0.1:5088"], urls);
    }
}
