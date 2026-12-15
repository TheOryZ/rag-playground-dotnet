using RagPlayground.Core.Models;

namespace RagPlayground.Core.Retrieval;

/// <summary>A chunk found by similarity search. <paramref name="Score"/> is cosine similarity (1 = identical direction).</summary>
public sealed record RetrievedChunk(Chunk Chunk, double Score);

/// <summary>Where chunks and their embeddings are stored and searched (ADR-0002). Implementations live in Infrastructure.</summary>
public interface IChunkStore
{
    Task EnsureSchemaAsync(CancellationToken ct);

    /// <summary>True when a chunk with this source, index and content hash is already stored (so it need not be embedded again).</summary>
    Task<bool> ExistsAsync(string sourcePath, int chunkIndex, string contentHash, CancellationToken ct);

    /// <summary>Inserts the chunk, or updates it when the same (source, index) already exists.</summary>
    Task UpsertAsync(Chunk chunk, ReadOnlyMemory<float> embedding, CancellationToken ct);

    /// <summary>Removes chunks of a source whose index is <paramref name="keepCount"/> or higher (left over after a document got shorter).</summary>
    Task DeleteStaleAsync(string sourcePath, int keepCount, CancellationToken ct);

    /// <summary>The <paramref name="topK"/> most similar chunks, best first.</summary>
    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken ct);
}
