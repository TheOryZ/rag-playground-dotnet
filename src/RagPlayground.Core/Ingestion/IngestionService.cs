using Microsoft.Extensions.AI;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Ingestion;

/// <param name="Documents">Bulunan belgeler (markdown ve çıkarıcısı olan türler, örneğin Word).</param>
/// <param name="Chunks">Belgelerin oluşturduğu parçalar (yeni ve değişmemiş).</param>
/// <param name="Skipped">Aynı içerikle zaten kayıtlı olan, bu yüzden yeniden embedding üretilmeyen parçalar.</param>
public sealed record IngestionResult(int Documents, int Chunks, int Skipped);

/// <summary>
/// Belgeleri yükler, parçalara böler, değişenleri embedding'e çevirir ve saklar.
/// Bir parça (kaynak, sıra) ile tanımlanır ve içerik özetiyle (hash) karşılaştırılır; yüklemeyi tekrar çalıştırmak
/// yalnızca yeni veya değişen parçaları embedding'e çevirir. Kısalan bir belgeden artakalan parçalar silinir.
/// Bilinen sınır: diskten silinen belgeler depodan silinmez.
/// </summary>
public sealed class IngestionService(
    IChunkStore store,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    int maxChars = 800,
    int overlapChars = 100,
    IReadOnlyList<IDocumentExtractor>? extractors = null)
{
    /// <param name="onUnreadable">Verilirse okunamayan dosyalar atlanır ve (yol, neden) ile bildirilir; verilmezse ilk okunamayan dosyada yükleme durur.</param>
    public async Task<IngestionResult> IngestAsync(string root, CancellationToken ct, Action<string, string>? onUnreadable = null)
    {
        var documents = DocumentLoader.LoadDirectory(root, extractors, onUnreadable);
        int totalChunks = 0, skipped = 0;

        foreach (var document in documents)
        {
            var chunks = Chunker.Split(document, maxChars, overlapChars);

            var pending = new List<Chunk>();
            foreach (var chunk in chunks)
            {
                if (await store.ExistsAsync(chunk.SourcePath, chunk.Index, chunk.ContentHash, ct)) skipped++;
                else pending.Add(chunk);
            }

            if (pending.Count > 0)
            {
                // One call per document: fewer round trips than one call per chunk.
                var embeddings = await embedder.GenerateAsync(
                    pending.Select(c => c.TextForEmbedding).ToList(), cancellationToken: ct);
                if (embeddings.Count != pending.Count)
                    throw new InvalidOperationException(
                        $"The embedding model returned {embeddings.Count} vectors for {pending.Count} chunks of '{document.RelativePath}'.");

                for (var i = 0; i < pending.Count; i++)
                    await store.UpsertAsync(pending[i], embeddings[i].Vector, ct);
            }

            await store.DeleteStaleAsync(document.RelativePath, chunks.Count, ct);
            totalChunks += chunks.Count;
        }

        return new IngestionResult(documents.Count, totalChunks, skipped);
    }
}
