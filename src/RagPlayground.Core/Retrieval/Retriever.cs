using Microsoft.Extensions.AI;

namespace RagPlayground.Core.Retrieval;

/// <summary>
/// How many chunks to fetch and how similar a chunk must be to count as relevant.
/// <see cref="MinScore"/> default 0.45 was chosen from measurements with bge-m3 on the synthetic dataset
/// (docs/experiments/turkish-retrieval.md): the best chunk of answerable questions scored at least 0.551 (Turkish) and
/// 0.582 (English), unrelated questions at most 0.339 (Turkish) and 0.358 (English), so 0.45 keeps a margin of about
/// 0.09-0.10 on both sides. The sample is small and score scales differ per embedding model (nomic-embed-text needed
/// about 0.54): recalibrate whenever the model changes.
/// </summary>
public sealed record RetrievalOptions(int TopK = 4, double MinScore = 0.45)
{
    public int TopK { get; } = TopK >= 1 ? TopK : throw new ArgumentOutOfRangeException(nameof(TopK), "TopK must be at least 1.");
    public double MinScore { get; } = MinScore is >= 0 and <= 1 ? MinScore : throw new ArgumentOutOfRangeException(nameof(MinScore), "MinScore must be between 0 and 1.");
}

/// <summary>
/// Turns a question into a vector and finds the most similar stored chunks.
/// It must use the same embedding model that was used during ingestion; vectors from different models cannot be compared.
/// </summary>
public sealed class Retriever(
    IChunkStore store,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    RetrievalOptions? options = null)
{
    private readonly RetrievalOptions _options = options ?? new RetrievalOptions();

    public async Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(string question, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(question)) return [];

        var embedding = await embedder.GenerateAsync(question, cancellationToken: ct);
        var found = await store.SearchAsync(embedding.Vector, _options.TopK, ct);
        return found.Where(r => r.Score >= _options.MinScore).ToList();
    }
}
