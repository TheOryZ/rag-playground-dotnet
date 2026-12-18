using System.Text.Json;
using System.Globalization;
using RagPlayground.Core.Ingestion;
using RagPlayground.Infrastructure.Sql;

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
        var all = Load().GetProperty("answerable").EnumerateArray().Concat(Load().GetProperty("unrelated").EnumerateArray())
            .Concat(Load().GetProperty("sales").EnumerateArray()).ToList();

        Assert.All(all, q =>
        {
            Assert.False(string.IsNullOrWhiteSpace(q.GetProperty("question").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(q.GetProperty("questionTr").GetString()));
        });
        Assert.Equal(all.Count, all.Select(q => q.GetProperty("id").GetString()).Distinct().Count());
    }

    private static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);

    [Fact]
    public void TheSalesQuestions_HaveToolsAndFacts_AndTheNumbersMatchTheSeedData()
    {
        var (customers, orders) = SalesSeed.Generate();
        var expected = new Dictionary<string, string>
        {
            ["sales-de-march"] = Money(orders.Where(o => o.Region == "DE" && o.Date >= new DateOnly(2026, 3, 1) && o.Date <= new DateOnly(2026, 3, 31)).Sum(o => o.Amount)),
            ["sales-top-q1"] = customers[orders.Where(o => o.Date <= new DateOnly(2026, 3, 31)).GroupBy(o => o.CustomerIndex)
                .OrderByDescending(g => g.Sum(o => o.Amount)).First().Key],
            ["sales-best-region"] = orders.GroupBy(o => o.Region).OrderByDescending(g => g.Sum(o => o.Amount)).First().Key,
            ["sales-express"] = Money(orders.Where(o => o.ServiceLine == "Express").Sum(o => o.Amount)),
            ["sales-pl-june"] = orders.Count(o => o.Region == "PL" && o.Date >= new DateOnly(2026, 6, 1) && o.Date <= new DateOnly(2026, 6, 30)).ToString(CultureInfo.InvariantCulture),
            ["mixed-fuel-de"] = Money(orders.Where(o => o.Region == "DE" && o.Date >= new DateOnly(2026, 3, 1) && o.Date <= new DateOnly(2026, 3, 31)).Sum(o => o.Amount)),
            ["mixed-locker-nl"] = Money(orders.Where(o => o.Region == "NL" && o.Date >= new DateOnly(2026, 4, 1) && o.Date <= new DateOnly(2026, 4, 30)).Sum(o => o.Amount)),
        };

        var items = Load().GetProperty("sales").EnumerateArray().ToList();
        Assert.Equal(expected.Keys.Order(), items.Select(i => i.GetProperty("id").GetString()!).Order());
        foreach (var item in items)
        {
            var id = item.GetProperty("id").GetString()!;
            Assert.NotEmpty(item.GetProperty("expectedTools").EnumerateArray());
            var groups = item.GetProperty("expectedFacts").EnumerateArray().Select(g => g.EnumerateArray().Select(f => f.GetString()!).ToList()).ToList();
            Assert.All(groups, g => Assert.NotEmpty(g));
            Assert.True(groups.Any(g => g.Any(f => f.Contains(expected[id], StringComparison.Ordinal))),
                $"{id}: the seed gives '{expected[id]}' but the golden facts are {string.Join(" / ", groups.Select(g => string.Join("|", g)))}");
        }
    }
}
