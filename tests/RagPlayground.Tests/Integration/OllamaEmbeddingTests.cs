using Microsoft.Extensions.AI;
using RagPlayground.Infrastructure.Ai;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Integration;

/// <summary>nomic-embed-text ve bge-m3 kurulu yerel Ollama sunucusu gerekir.</summary>
[Trait("Category", "Integration")]
public class OllamaEmbeddingTests(ITestOutputHelper output)
{

    private static double Cosine(ReadOnlyMemory<float> a, ReadOnlyMemory<float> b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a.Span[i] * b.Span[i];
            na += a.Span[i] * a.Span[i];
            nb += b.Span[i] * b.Span[i];
        }
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    [Theory]
    [InlineData("nomic-embed-text", 768)]
    [InlineData("bge-m3", 1024)]
    public async Task Embeddings_HaveTheConfiguredSize_AndRelatedTextsAreCloser(string model, int dimensions)
    {
        var Options = new OllamaOptions("http://127.0.0.1:11434", "llama3.2:3b", model, dimensions);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        await OllamaPreflight.CheckAsync(Options, http, default);   // clear failure message if Ollama is not ready

        var generator = OllamaClients.CreateEmbeddingGenerator(Options);
        var result = await generator.GenerateAsync(new[]
        {
            "How many vacation days do employees get per year?",
            "Annual leave entitlement is 24 working days after three years of service.",
            "The forklift speed limit indoors is 10 km per hour."
        });

        var (question, related, unrelated) = (result[0].Vector, result[1].Vector, result[2].Vector);
        output.WriteLine($"{model} dims={question.Length} related={Cosine(question, related):F3} unrelated={Cosine(question, unrelated):F3}");

        Assert.Equal(dimensions, question.Length);
        Assert.True(Cosine(question, related) > Cosine(question, unrelated));
    }
}
