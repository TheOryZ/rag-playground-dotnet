namespace RagPlayground.Tests;

/// <summary>Eş anlamlı soru setinin dürüstlüğü: beklenen kaynak ve olgu gerçekten Türkçe belgelerde olmalı.</summary>
public class SynonymQuestionsTests
{
    [Fact]
    public void ExpectedSourceAndFact_ExistInTheTurkishDocuments()
    {
        var root = Path.Combine(GoldenQuestions.RepoRoot(), "data", "kestrel-haul-tr");
        foreach (var q in SynonymQuestions.All)
        {
            var text = File.ReadAllText(Path.Combine(root, q.Source));
            Assert.True(q.Facts.Any(f => text.Contains(f, StringComparison.OrdinalIgnoreCase)), $"{q.Id}: none of the facts is in {q.Source}");
        }
    }

    [Fact]
    public void SynonymQuestion_DiffersFromThePlainOne() =>
        Assert.All(SynonymQuestions.All, q => Assert.NotEqual(q.Plain, q.Synonym));
}
