using System.Text.Json;
using RagPlayground.Core.Ingestion;

namespace RagPlayground.Tests;

/// <summary>Değerlendirme tohumunu dürüst tutar: beklenen her kaynak ve olgu veri setinde gerçekten bulunmalıdır.</summary>
public class GoldenQuestionsTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "kestrel-haul")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static JsonElement Load() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "tests", "RagPlayground.Tests", "golden-questions.json"))).RootElement;

    [Fact]
    public void EveryAnswerableQuestion_PointsToAnExistingDocumentThatContainsTheExpectedFact()
    {
        var docs = DocumentLoader.LoadDirectory(Path.Combine(RepoRoot(), "data", "kestrel-haul"),
                [new RagPlayground.Infrastructure.Documents.DocxExtractor(), new RagPlayground.Infrastructure.Documents.PdfExtractor()])
            .ToDictionary(d => d.RelativePath, d => d.Text);

        foreach (var q in Load().GetProperty("answerable").EnumerateArray())
        {
            var id = q.GetProperty("id").GetString();
            var source = q.GetProperty("expectedSource").GetString()!;
            Assert.True(docs.ContainsKey(source), $"{id}: source '{source}' does not exist");
            var facts = q.GetProperty("expectedFacts").EnumerateArray().Select(f => f.GetString()!).ToList();
            Assert.True(facts.Any(f => docs[source].Contains(f, StringComparison.OrdinalIgnoreCase)),
                $"{id}: none of [{string.Join(", ", facts)}] found in {source}");
        }
    }

    [Fact]
    public void EveryQuestion_HasEnglishAndTurkishText_AndIdsAreUnique()
    {
        var all = Load().GetProperty("answerable").EnumerateArray().Concat(Load().GetProperty("unrelated").EnumerateArray()).ToList();

        Assert.All(all, q =>
        {
            Assert.False(string.IsNullOrWhiteSpace(q.GetProperty("question").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(q.GetProperty("questionTr").GetString()));
        });
        Assert.Equal(all.Count, all.Select(q => q.GetProperty("id").GetString()).Distinct().Count());
    }
}
