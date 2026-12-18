using System.ComponentModel;
using System.Text;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;

namespace RagPlayground.Core.Answering;

/// <summary>
/// Ajanın belge arama aracı. Mevcut <see cref="Retriever"/>'ı sarar. Ajan bulut modeliyle çalıştığı için araç sonucu buluta gider;
/// bu yüzden gizli parçalar (belge işareti, kategori ya da kaynak listesi, bkz. <see cref="ModelRouter.ForHosted"/>) burada elenir ve
/// hiçbir çıktıda ne metinleri ne kaynak adları ne de "gizli belge var" ipucu geçer. Sonuç, belge metni talimat içerebileceği için
/// &lt;tool_result&gt; içinde VERİ olarak işaretlenir ve '&lt;' kaçırılır (<see cref="PromptBuilder"/> ile aynı savunma).
/// </summary>
public sealed class SearchDocumentsTool(Retriever retriever, ModelRouter router, ToolEvidence evidence)
{
    public const string NoMatch = "No matching documents.";

    [Description("Searches the company documents (policies, handbooks, FAQs, guides) and returns the most relevant passages with their source file and page. " +
                 "Use it for questions about rules, procedures, prices, surcharges, hours and other document content. It does not contain sales figures.")]
    public async Task<string> SearchDocuments(
        [Description("The search query, in the language of the documents or the question")] string query,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return "Error: the query must not be empty.";

        var found = await retriever.RetrieveAsync(query, ct);
        var kept = router.ForHosted(found).Kept;
        evidence.RecordDocuments(query.Trim(), kept);

        var sb = new StringBuilder("<tool_result tool=\"SearchDocuments\">\n");
        if (kept.Count == 0) sb.AppendLine(NoMatch);
        foreach (var hit in kept)
        {
            var page = hit.Chunk.Page is { } p ? $" (p. {p})" : "";
            sb.AppendLine($"<document source=\"{Attribute(hit.Chunk.SourcePath)}{page}\" heading=\"{Attribute(hit.Chunk.Heading)}\">");
            sb.AppendLine(Escape(hit.Chunk.Content));
            sb.AppendLine("</document>");
        }
        return sb.Append("</tool_result>").ToString();
    }

    private static string Escape(string text) => text.Replace("<", "&lt;");

    private static string Attribute(string text) => Escape(text).Replace("\"", "&quot;");
}
