using RagPlayground.Core.Models;

namespace RagPlayground.Core.Retrieval;

/// <summary>Benzerlik aramasıyla bulunan parça. <paramref name="Score"/> cosine benzerliğidir (1 = aynı yön).</summary>
public sealed record RetrievedChunk(Chunk Chunk, double Score);

/// <summary>Parçaların ve embedding'lerinin saklandığı ve arandığı yer (ADR-0002). Uygulamaları Infrastructure içindedir.</summary>
public interface IChunkStore
{
    Task EnsureSchemaAsync(CancellationToken ct);

    /// <summary>Bu kaynak, sıra ve içerik özetine sahip bir parça zaten kayıtlıysa true (yani yeniden embedding üretmeye gerek yoktur).</summary>
    Task<bool> ExistsAsync(string sourcePath, int chunkIndex, string contentHash, CancellationToken ct);

    /// <summary>Parçayı ekler; aynı (kaynak, sıra) zaten varsa günceller.</summary>
    Task UpsertAsync(Chunk chunk, ReadOnlyMemory<float> embedding, CancellationToken ct);

    /// <summary>Bir kaynağın, sırası <paramref name="keepCount"/> veya daha büyük olan parçalarını siler (belge kısaldıktan sonra artakalanlar).</summary>
    Task DeleteStaleAsync(string sourcePath, int keepCount, CancellationToken ct);

    /// <summary>En benzer <paramref name="topK"/> parça, en iyisi önce.</summary>
    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken ct);
}
