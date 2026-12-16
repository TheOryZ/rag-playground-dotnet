using System.Text.Json;

namespace RagPlayground.Tests;

/// <summary>The golden questions (tests/RagPlayground.Tests/golden-questions.json) as test data.</summary>
public static class GoldenQuestions
{
    public sealed record Item(string Id, string En, string Tr, string? ExpectedSource, string[] ExpectedFacts);

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "kestrel-haul")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static readonly Lazy<JsonElement> Root = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "tests", "RagPlayground.Tests", "golden-questions.json"))).RootElement);

    public static IReadOnlyList<Item> Answerable() => Root.Value.GetProperty("answerable").EnumerateArray()
        .Select(q => new Item(q.GetProperty("id").GetString()!, q.GetProperty("question").GetString()!, q.GetProperty("questionTr").GetString()!,
            q.GetProperty("expectedSource").GetString(), q.GetProperty("expectedFacts").EnumerateArray().Select(f => f.GetString()!).ToArray()))
        .ToList();

    public static IReadOnlyList<Item> Unrelated() => Root.Value.GetProperty("unrelated").EnumerateArray()
        .Select(q => new Item(q.GetProperty("id").GetString()!, q.GetProperty("question").GetString()!, q.GetProperty("questionTr").GetString()!, null, []))
        .ToList();

    public static TheoryData<string, string> AnswerableIdAndLanguage()
    {
        var data = new TheoryData<string, string>();
        foreach (var q in Answerable()) { data.Add(q.Id, "en"); data.Add(q.Id, "tr"); }
        return data;
    }

    public static TheoryData<string, string> UnrelatedIdAndLanguage()
    {
        var data = new TheoryData<string, string>();
        foreach (var q in Unrelated()) { data.Add(q.Id, "en"); data.Add(q.Id, "tr"); }
        return data;
    }

    public static string Text(Item item, string language) => language == "tr" ? item.Tr : item.En;
}
