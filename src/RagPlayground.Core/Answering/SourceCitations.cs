using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Answering;

/// <summary>
/// Kaynak listesi: yalnızca en iyi parçası genel en iyi parçanın skoruna <paramref name="window"/> kadar yakın olan belgeler, en iyi eşleşme önce;
/// sayfalı belgelerde "dosya.pdf (p. 2, 3)". <paramref name="excluded"/> modelin hiç görmediği (gizli) kaynaklardır. RagAnswerer ve ajan paylaşır.
/// </summary>
public static class SourceCitations
{
    public static IReadOnlyList<string> ForDocuments(
        IReadOnlyList<RetrievedChunk> chunks, double window, Messages messages, IReadOnlyCollection<string>? excluded = null)
    {
        if (chunks.Count == 0) return [];
        var best = chunks.Max(c => c.Score);
        return chunks
            .GroupBy(c => c.Chunk.SourcePath)
            .Where(g => g.Max(c => c.Score) >= best - window - 1e-9)
            .Where(g => excluded is null || !excluded.Contains(g.Key, StringComparer.OrdinalIgnoreCase))
            .Select(g => Cite(g.Key, g.Where(c => c.Score >= best - window - 1e-9), messages))
            .ToList();   // GroupBy keeps first-appearance order, i.e. best match first
    }

    /// <summary>"docs/a.pdf (p. 3, 5)": the pages of the document's chunks that are close to the best match; plain path when it has no pages.</summary>
    private static string Cite(string path, IEnumerable<RetrievedChunk> relevant, Messages messages)
    {
        var pages = relevant.Select(c => c.Chunk.Page).OfType<int>().Distinct().Order().ToList();
        return pages.Count == 0 ? path : $"{path} ({messages.PageLabel} {string.Join(", ", pages)})";
    }
}
