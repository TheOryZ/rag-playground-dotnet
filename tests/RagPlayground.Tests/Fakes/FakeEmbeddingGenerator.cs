using Microsoft.Extensions.AI;

namespace RagPlayground.Tests.Fakes;

/// <summary>Embedding'e çevirmesi istenen her metni kaydeden, deterministik embedding üreticisi.</summary>
public sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public List<string> EmbeddedTexts { get; } = [];
    public int Calls { get; private set; }

    /// <summary>Ayarlanırsa, girdi sayısından bağımsız olarak bu kadar embedding döndürür.</summary>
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
