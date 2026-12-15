using Microsoft.Extensions.AI;

namespace RagPlayground.Core.Retrieval;

/// <summary>
/// How many chunks to fetch and how similar a chunk must be to count as relevant.
/// <see cref="MinScore"/> default 0.55 was chosen from measurements with nomic-embed-text on the synthetic dataset
/// (see RetrievalEndToEndTests): unrelated questions scored at most 0.453, while the best chunk for answerable
/// questions scored between 0.616 and 0.839 (the weakest right-document chunk was 0.608). The sample is small,
/// so treat it as a calibrated starting point, not a universal constant; it depends on the embedding model.
/// </summary>
public sealed record RetrievalOptions(int TopK = 4, double MinScore = 0.55)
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
