using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Review;
using RagPlayground.Infrastructure.Documents;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Review;

/// <summary>
/// Tarayıcıyı gerçek (sentetik) veri setinde ölçer: işaret yokmuş gibi her belgenin metnini tarar.
/// İstenen: gizli iki belge yakalanır. Yanlış alarmlar bilinen, belgelenmiş bir kümedir (docs/experiments/review-scanner.md).
/// </summary>
public sealed class ScannerDatasetTests(ITestOutputHelper output)
{
    private static readonly string[] ConfidentialDocuments = ["hr/salary-bands.md", "hr/disciplinary-case-log.md"];

    /// <summary>Gizli işareti olmayan ama tarayıcının işaretlediği belgeler: her biri okunup yanlış alarm olarak değerlendirildi.</summary>
    private static readonly string[] KnownFalseAlarms = [];

    private static IReadOnlyList<(string Path, ScanResult Scan)> ScanFolder(string folder)
    {
        var documents = DocumentLoader.LoadDirectory(folder, [new DocxExtractor(), new PdfExtractor()]);
        return documents.Select(d => (d.RelativePath, SensitivityScanner.Scan(d.Text))).ToList();
    }

    [Fact]
    public void Dataset_ScannerFlagsTheConfidentialDocuments_AndFalseAlarmsAreExactlyTheDocumentedSet()
    {
        var results = ScanFolder(Path.Combine(GoldenQuestions.RepoRoot(), "data", "kestrel-haul"));
        Assert.Equal(26, results.Count);

        foreach (var (path, scan) in results.Where(r => r.Scan.IsSuspicious))
            output.WriteLine($"FLAGGED {path}: " + string.Join(" | ", scan.Signals.Select(s => $"[{s.Name}] {s.Excerpt}")));

        foreach (var confidential in ConfidentialDocuments)
            Assert.Contains(results, r => r.Path == confidential && r.Scan.IsSuspicious);

        var flaggedInternal = results
            .Where(r => r.Scan.IsSuspicious && !ConfidentialDocuments.Contains(r.Path))
            .Select(r => r.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert.Equal(KnownFalseAlarms.OrderBy(p => p, StringComparer.Ordinal).ToArray(), flaggedInternal);
    }

    [Fact]
    public void TurkishDocuments_AreAlsoScanned_AndNoneIsFlaggedBySilentRules()
    {
        // Türkçe çeviriler (kestrel-haul-tr) gizli belge içermez; burada yalnızca taramanın Türkçe metinde çalıştığı ve
        // sonucun görünür olduğu kaydedilir (yanlış alarm sayısı raporda).
        var folder = Path.Combine(GoldenQuestions.RepoRoot(), "data", "kestrel-haul-tr");
        var results = ScanFolder(folder);
        Assert.NotEmpty(results);
        foreach (var (path, scan) in results.Where(r => r.Scan.IsSuspicious))
            output.WriteLine($"FLAGGED-TR {path}: " + string.Join(" | ", scan.Signals.Select(s => $"[{s.Name}] {s.Excerpt}")));
        Assert.Empty(results.Where(r => r.Scan.IsSuspicious).Select(r => r.Path));
    }
}
