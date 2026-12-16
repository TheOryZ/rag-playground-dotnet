using System.Net;
using System.Text;
using RagPlayground.Infrastructure.Ai;

namespace RagPlayground.Tests.Ai;

public class OllamaSetupTests
{
    private static readonly OllamaOptions Options =
        new("http://localhost:11434", "llama3.2:3b", "nomic-embed-text");

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(respond(request));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string Embedding(int dims) =>
        "{\"embeddings\":[[" + string.Join(",", Enumerable.Repeat("0.1", dims)) + "]]}";

    private static HttpClient Client(int embeddingDims, string tagsJson =
        "{\"models\":[{\"name\":\"llama3.2:3b\"},{\"name\":\"nomic-embed-text:latest\"}]}") =>
        new(new FakeHandler(req => req.RequestUri!.AbsolutePath.EndsWith("/api/tags")
            ? Json(tagsJson)
            : Json(Embedding(embeddingDims))));

    [Fact]
    public async Task Preflight_Passes_WhenEverythingIsCorrect()
    {
        await OllamaPreflight.CheckAsync(Options, Client(768), CancellationToken.None);
    }

    [Fact]
    public async Task Preflight_Throws_WhenEmbeddingDimensionIsNot768()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OllamaPreflight.CheckAsync(Options, Client(512), CancellationToken.None));
        Assert.Contains("768", ex.Message);
    }

    [Fact]
    public async Task Preflight_Passes_WhenConfiguredDimensionMatchesTheModel()
    {
        var options = Options with { EmbeddingModel = "bge-m3", EmbeddingDimensions = 1024 };
        var http = Client(1024, "{\"models\":[{\"name\":\"llama3.2:3b\"},{\"name\":\"bge-m3:latest\"}]}");

        await OllamaPreflight.CheckAsync(options, http, CancellationToken.None);
    }

    [Fact]
    public async Task Preflight_Throws_WhenModelReturnsDifferentSizeThanConfigured()
    {
        var options = Options with { EmbeddingDimensions = 1024 };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OllamaPreflight.CheckAsync(options, Client(768), CancellationToken.None));

        Assert.Contains("1024", ex.Message);
        Assert.Contains("768", ex.Message);
    }

    [Fact]
    public async Task Preflight_Throws_WhenServerUnreachable()
    {
        var http = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("refused")));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OllamaPreflight.CheckAsync(Options, http, CancellationToken.None));
        Assert.Contains("Ollama", ex.Message);
    }

    [Fact]
    public async Task Preflight_Throws_WhenModelIsNotInstalled()
    {
        var http = Client(768, "{\"models\":[{\"name\":\"llama3.2:3b\"}]}");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OllamaPreflight.CheckAsync(Options, http, CancellationToken.None));
        Assert.Contains("nomic-embed-text", ex.Message);
    }
}
