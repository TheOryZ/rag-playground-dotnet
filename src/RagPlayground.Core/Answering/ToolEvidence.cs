using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Answering;

/// <summary>
/// Ajanın TEK bir koşusunda araçların ne döndürdüğünün kaydı: CLI'da gösterilen araç satırları, kaynak listesi ve dayanak kontrolünün
/// "görülen metni". Satış sonucu sentetik bir parça sayılır (kaynak "sales database (Araç)"), böylece <see cref="GroundingCheck"/>
/// belge parçalarıyla aynı yoldan çalışır. Koşular arasında paylaşılmaz.
/// </summary>
public sealed class ToolEvidence
{
    private readonly object _gate = new();
    private readonly List<string> _lines = [];
    private readonly List<RetrievedChunk> _chunks = [];
    private readonly List<string> _salesSources = [];

    /// <summary>"[tool] Ad(argümanlar) -> özet" biçiminde, çağrı sırasıyla.</summary>
    public IReadOnlyList<string> Lines { get { lock (_gate) return _lines.ToList(); } }

    /// <summary>Kullanılan satış araçları, "sales database (GetSalesTotal)" biçiminde, benzersiz, ilk kullanım sırasıyla.</summary>
    public IReadOnlyList<string> SalesSources { get { lock (_gate) return _salesSources.ToList(); } }

    /// <summary>Modelin gördüğü her şey: SearchDocuments'ın döndürdüğü belge parçaları ve satış sonuçları.</summary>
    public IReadOnlyList<RetrievedChunk> AsChunks() { lock (_gate) return _chunks.ToList(); }

    public void RecordCall(string tool, string arguments, string resultText)
    {
        lock (_gate)
        {
            _lines.Add($"[tool] {tool}({arguments}) -> {resultText.ReplaceLineEndings(" ")}");
            var source = $"sales database ({tool})";
            if (!_salesSources.Contains(source)) _salesSources.Add(source);
            _chunks.Add(new RetrievedChunk(new Chunk(source, "sales", tool, _chunks.Count, resultText, ContentHash: ""), Score: 1.0));
        }
    }

    public void RecordDocuments(string query, IReadOnlyList<RetrievedChunk> returned)
    {
        lock (_gate)
        {
            _lines.Add($"[tool] SearchDocuments(query={query}) -> {returned.Count} chunk(s)");
            _chunks.AddRange(returned);
        }
    }
}
