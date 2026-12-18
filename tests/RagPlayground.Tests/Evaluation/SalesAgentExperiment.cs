using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Infrastructure.Agents;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;
using RagPlayground.Tests.Integration;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Evaluation;

/// <summary>
/// Gerçek Gemini + gerçek bge-m3 + kalıcı veritabanı (veri seti yüklenmiş, `seed-sales` çalıştırılmış olmalı): ajan satış, karışık, belge ve alakasız
/// soruları nasıl yanıtlıyor? Hiçbir şeyi değiştirmez. Anahtar yoksa veya kota doluysa "ölçülemedi" yazar ve durur; sahte sonuç üretmez.
/// Çalıştırma: RAG_RUN_EVAL=1 dotnet test --filter SalesAgentExperiment. docs/experiments/sales-agent.md dosyasını yazar.
/// </summary>
public class SalesAgentExperiment(ITestOutputHelper output)
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(12);   // free-tier requests-per-minute limit

    private sealed class ErrorCapturingChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        public string? LastError { get; private set; }
        public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            try { return await base.GetResponseAsync(messages, options, cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LastError = $"{ex.GetType().Name}: {Clean(ex.Message)}";
                throw;
            }
        }
    }

    private static string Clean(string text)
    {
        var line = Regex.Replace(text.ReplaceLineEndings(" "), @"AIza[0-9A-Za-z_-]+", "AIza***");
        return line.Length > 160 ? line[..160] + "..." : line;
    }

    private sealed record Row(string Label, string Verdict, string Detail);

    [EvaluationFact]
    public async Task Measure_SalesAgent()
    {
        var path = Path.Combine(GoldenQuestions.RepoRoot(), "docs", "experiments", "sales-agent.md");
        var key = GeminiTestKey.Get();
        if (key is null) { await Write(path, NotMeasured("no Gemini key (RAG_Gemini__ApiKey) was available")); return; }

        var connection = Environment.GetEnvironmentVariable("RAG_EVAL_SQL")
            ?? @"Server=localhost\SQL2025;Database=RagPlayground;Integrated Security=True;TrustServerCertificate=True";
        var ollama = new OllamaOptions("http://127.0.0.1:11434", "llama3.2:3b", "bge-m3", 1024);
        var retriever = new Retriever(new SqlServerChunkStore(connection, 1024), OllamaClients.CreateEmbeddingGenerator(ollama));
        var hosted = new ErrorCapturingChatClient(GeminiClients.CreateChatClient(new GeminiOptions(key, "gemini-3.1-flash-lite")));

        try { await hosted.GetResponseAsync("ping"); }
        catch (Exception) { await Write(path, NotMeasured($"the Gemini probe request failed ({hosted.LastError})")); return; }

        var requests = 0;
        var agent = new MafQuestionAgent(hosted, retriever, new ModelRouter(new RoutingOptions([], [])), new SqlServerSalesStore(connection), () => requests++);

        var sales = new List<Row>();
        foreach (var item in Items("sales"))
            foreach (var lang in new[] { "en", "tr" })
                sales.Add(await Ask(agent, hosted, $"{item.Id} [{lang}]", item.Text(lang), item.Tools, item.FactGroups));

        var documents = new List<Row>();
        foreach (var q in GoldenQuestions.Answerable())
            foreach (var lang in new[] { "en", "tr" })
                documents.Add(await Ask(agent, hosted, $"{q.Id} [{lang}]", GoldenQuestions.Text(q, lang), [], [RagAnswerGoldenTests.Accepted[q.Id].ToList()]));

        var unrelated = new List<Row>();
        foreach (var q in GoldenQuestions.Unrelated())
            foreach (var lang in new[] { "en", "tr" })
                unrelated.Add(await Ask(agent, hosted, $"{q.Id} [{lang}]", GoldenQuestions.Text(q, lang), [], null));

        var sb = new StringBuilder();
        sb.AppendLine("# Experiment: the sales agent on real Gemini");
        sb.AppendLine();
        sb.AppendLine($"Run: {DateTime.Now:yyyy-MM-dd HH:mm}. gemini-3.1-flash-lite, MafQuestionAgent (document search + 3 sales tools), bge-m3, persistent database (26 documents, 1,200 synthetic orders). " +
                      $"One run per question and language; about {requests} hosted requests in total. CORRECT = grounded answer that contains every expected fact (and used the expected tools); " +
                      "REFUSED = the agent said it could not find it; WRONG = a grounded answer that misses a fact or skips a tool; NO_ANSWER = the agent could not run (error shown).");
        sb.AppendLine();
        Table(sb, "Sales and mixed questions", sales);
        Table(sb, "Document questions through the agent (the 12 golden document questions)", documents);
        sb.AppendLine("## Unrelated questions (must be refused)");
        sb.AppendLine();
        sb.AppendLine("| Question | Result |");
        sb.AppendLine("|---|---|");
        foreach (var r in unrelated) sb.AppendLine($"| {r.Label} | {(r.Verdict == "REFUSED" ? "refused (correct)" : r.Verdict + " - " + r.Detail)} |");
        sb.AppendLine();
        await Write(path, sb.ToString());
        output.WriteLine(sb.ToString());
    }

    private sealed record SalesItem(string Id, string En, string Tr, List<string> Tools, List<List<string>> FactGroups)
    {
        public string Text(string lang) => lang == "tr" ? Tr : En;
    }

    private static IEnumerable<SalesItem> Items(string section)
    {
        var root = JsonDocument.Parse(File.ReadAllText(Path.Combine(GoldenQuestions.RepoRoot(), "tests", "RagPlayground.Tests", "golden-questions.json"))).RootElement;
        return root.GetProperty(section).EnumerateArray().Select(i => new SalesItem(
            i.GetProperty("id").GetString()!, i.GetProperty("question").GetString()!, i.GetProperty("questionTr").GetString()!,
            i.GetProperty("expectedTools").EnumerateArray().Select(t => t.GetString()!).ToList(),
            i.GetProperty("expectedFacts").EnumerateArray().Select(g => g.EnumerateArray().Select(f => f.GetString()!).ToList()).ToList())).ToList();
    }

    private static async Task<Row> Ask(MafQuestionAgent agent, ErrorCapturingChatClient hosted, string label, string question,
        List<string> expectedTools, List<List<string>>? factGroups)
    {
        await Task.Delay(Pause);
        var answer = await agent.TryAnswerAsync(question, default);
        if (answer is null) return new Row(label, "NO_ANSWER", hosted.LastError ?? "agent returned null");
        if (!answer.Grounded) return new Row(label, "REFUSED", Clean(answer.Text));
        if (factGroups is null) return new Row(label, "WRONG", "answered an unrelated question: " + Clean(answer.Text));

        var toolText = string.Join(" ", answer.ToolLines ?? []);
        var toolsOk = expectedTools.All(t => toolText.Contains($"] {t}(", StringComparison.Ordinal));
        var factsOk = factGroups.All(g => g.Any(f => answer.Text.Contains(f, StringComparison.OrdinalIgnoreCase)));
        return new Row(label, toolsOk && factsOk ? "CORRECT" : "WRONG",
            (toolsOk ? "" : "missing tool; ") + (factsOk ? "" : "missing fact; ") + Clean(answer.Text));
    }

    private static void Table(StringBuilder sb, string title, List<Row> rows)
    {
        sb.AppendLine($"## {title}");
        sb.AppendLine();
        sb.AppendLine($"Totals: {rows.Count(r => r.Verdict == "CORRECT")} correct, {rows.Count(r => r.Verdict == "REFUSED")} refused, " +
                      $"{rows.Count(r => r.Verdict == "WRONG")} wrong, {rows.Count(r => r.Verdict == "NO_ANSWER")} no answer, of {rows.Count}.");
        sb.AppendLine();
        sb.AppendLine("| Question | Result | Detail |");
        sb.AppendLine("|---|---|---|");
        foreach (var r in rows) sb.AppendLine($"| {r.Label} | {r.Verdict} | {r.Detail.Replace("|", "/")} |");
        sb.AppendLine();
    }

    private static string NotMeasured(string reason) =>
        $"# Experiment: the sales agent on real Gemini\n\nRun: {DateTime.Now:yyyy-MM-dd HH:mm}. **Not measured**: {reason}. " +
        "The experiment never produces results without a working hosted model. Run it again with `RAG_RUN_EVAL=1 dotnet test --filter SalesAgentExperiment`.\n";

    private static Task Write(string path, string text) => File.WriteAllTextAsync(path, text);
}
