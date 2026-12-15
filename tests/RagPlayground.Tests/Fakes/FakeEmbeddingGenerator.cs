using Microsoft.Extensions.AI;

namespace RagPlayground.Tests.Fakes;

/// <summary>Deterministic embedding generator that records every text it is asked to embed.</summary>
public sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public List<string> EmbeddedTexts { get; } = [];
    public int Calls { get; private set; }

    /// <summary>When set, the generator returns this many embeddings regardless of the input count.</summary>
    public int? ForcedResultCount { get; set; }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls++;
        var texts = values.ToList();
        EmbeddedTexts.AddRange(texts);
        var count = ForcedResultCount ?? texts.Count;
        var result = new GeneratedEmbeddings<Embedding<float>>(
            Enumerable.Range(0, count).Select(i =>
            {
                var v = new float[768];
                v[0] = i < texts.Count ? texts[i].Length : 1;
                return new Embedding<float>(v);
            }).ToList());
        return Task.FromResult(result);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
