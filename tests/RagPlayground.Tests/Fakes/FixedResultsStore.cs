using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Tests.Fakes;

/// <summary>Arama her zaman verilen sonuçları döndürür (embedding'e bakmaz); Retriever'ın MinScore süzgeci yine uygulanır.</summary>
public sealed class FixedResultsStore(params RetrievedChunk[] results) : IChunkStore
{
    public int SearchCalls { get; private set; }

    public Task EnsureSchemaAsync(CancellationToken ct) => Task.CompletedTask;
    public Task<bool> ExistsAsync(string sourcePath, int chunkIndex, string contentHash, CancellationToken ct) => Task.FromResult(false);
    public Task UpsertAsync(Chunk chunk, ReadOnlyMemory<float> embedding, CancellationToken ct) => Task.CompletedTask;
    public Task DeleteStaleAsync(string sourcePath, int keepCount, CancellationToken ct) => Task.CompletedTask;
    public Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken ct)
    {
        SearchCalls++;
        return Task.FromResult<IReadOnlyList<RetrievedChunk>>(results);
    }
}
