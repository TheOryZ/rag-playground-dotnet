using Microsoft.Extensions.AI;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Ingestion;

/// <param name="Documents">Markdown files found.</param>
/// <param name="Chunks">Chunks the documents consist of (new and unchanged).</param>
/// <param name="Skipped">Chunks that were already stored with the same content, so they were not embedded again.</param>
public sealed record IngestionResult(int Documents, int Chunks, int Skipped);

/// <summary>
/// Load documents, split them into chunks, embed what changed and store it.
/// A chunk is identified by (source, index) and compared by its content hash, so running the ingestion again
/// only embeds new or modified chunks. Chunks left over from a document that got shorter are removed.
/// Known limit: documents that were deleted from disk are not removed from the store.
/// </summary>
public sealed class IngestionService(
    IChunkStore store,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    int maxChars = 800,
    int overlapChars = 100)
{
    public async Task<IngestionResult> IngestAsync(string root, CancellationToken ct)
    {
        var documents = MarkdownLoader.LoadDirectory(root);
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
