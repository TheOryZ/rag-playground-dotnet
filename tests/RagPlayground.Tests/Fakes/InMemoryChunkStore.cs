using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Tests.Fakes;

public sealed class InMemoryChunkStore : IChunkStore
{
    public Dictionary<(string Source, int Index), Chunk> Chunks { get; } = [];
    public int UpsertCount { get; private set; }

    public Task EnsureSchemaAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<bool> ExistsAsync(string sourcePath, int chunkIndex, string contentHash, CancellationToken ct) =>
        Task.FromResult(Chunks.TryGetValue((sourcePath, chunkIndex), out var c) && c.ContentHash == contentHash);

    public Task UpsertAsync(Chunk chunk, ReadOnlyMemory<float> embedding, CancellationToken ct)
    {
        UpsertCount++;
        Chunks[(chunk.SourcePath, chunk.Index)] = chunk;
        return Task.CompletedTask;
    }

    public Task DeleteStaleAsync(string sourcePath, int keepCount, CancellationToken ct)
    {
        foreach (var key in Chunks.Keys.Where(k => k.Source == sourcePath && k.Index >= keepCount).ToList())
            Chunks.Remove(key);
        return Task.CompletedTask;
    }

    /// <summary><see cref="SearchAsync"/>'in döndürdüğü sonuç (gerçek depo gibi en iyi önce sıralı varsayılır).</summary>
    public List<RetrievedChunk> SearchResults { get; } = [];
    public float[]? LastQuery { get; private set; }
    public int? LastTopK { get; private set; }

    public Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken ct)
    {
        LastQuery = queryEmbedding.ToArray();
        LastTopK = topK;
        return Task.FromResult<IReadOnlyList<RetrievedChunk>>(SearchResults.Take(topK).ToList());
    }
}
