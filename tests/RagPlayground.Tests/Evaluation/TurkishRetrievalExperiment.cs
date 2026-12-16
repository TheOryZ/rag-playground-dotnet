using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.AI;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Evaluation;

/// <summary>
/// Türkçe sorular için İngilizce belgeleri getirme yaklaşımlarını altın sorular üzerinde karşılaştırır:
///   A0 nomic-embed-text, İngilizce soru (kontrol)     A  nomic, Türkçe soru olduğu gibi
///   B  nomic, Türkçe soru yerel sohbet modeliyle İngilizceye çevrilir
///   C  bge-m3 (çok dilli), Türkçe soru                D  bge-m3, İngilizce soru (kontrol)
/// docs/experiments/turkish-retrieval.md dosyasını yazar. Çalıştırma: RAG_RUN_EVAL=1 dotnet test --filter TurkishRetrievalExperiment
/// </summary>
public class TurkishRetrievalExperiment(ITestOutputHelper output)
{
    private const string Server = @"Server=localhost\SQL2025;Integrated Security=True;TrustServerCertificate=True;Database=";
    private const string BaseUrl = "http://127.0.0.1:11434";
    private const string ChatModel = "llama3.2:3b";

    private sealed record Question(string Id, string En, string Tr, string? ExpectedSource);
    private sealed record Row(string Config, string Id, bool Answerable, int Rank, double Top1Score, string Top1Source, double Ms, string? Translation);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "kestrel-haul")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static List<Question> LoadQuestions()
    {
        var root = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "tests", "RagPlayground.Tests", "golden-questions.json"))).RootElement;
        return root.GetProperty("answerable").EnumerateArray()
            .Select(q => new Question(q.GetProperty("id").GetString()!, q.GetProperty("question").GetString()!,
                q.GetProperty("questionTr").GetString()!, q.GetProperty("expectedSource").GetString()))
            .Concat(root.GetProperty("unrelated").EnumerateArray()
                .Select(q => new Question(q.GetProperty("id").GetString()!, q.GetProperty("question").GetString()!,
                    q.GetProperty("questionTr").GetString()!, null)))
            .ToList();
    }

    private static async Task DropAsync(string database)
    {
        SqlConnection.ClearAllPools();
        await using var conn = new SqlConnection(Server + "master");
        await conn.OpenAsync();
        var cmd = new SqlCommand(
            """
            IF DB_ID(@n) IS NOT NULL
            BEGIN
                DECLARE @sql nvarchar(800) = N'ALTER DATABASE ' + QUOTENAME(@n) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@n);
                EXEC (@sql);
            END
            """, conn);
        cmd.Parameters.AddWithValue("@n", database);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<string> TranslateAsync(IChatClient chat, string turkish)
    {
        var response = await chat.GetResponseAsync(
        [
            new ChatMessage(ChatRole.System, "You are a translator. Translate the user's Turkish text to English. Output only the translation, nothing else."),
            new ChatMessage(ChatRole.User, turkish)
        ], new ChatOptions { Temperature = 0f });
        return response.Text.Trim().Trim('"');
    }

    private static async Task<(Retriever Retriever, IEmbeddingGenerator<string, Embedding<float>> Embedder, int Chunks)> SetUpAsync(
        OllamaOptions ollama, string database)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        await OllamaPreflight.CheckAsync(ollama, http, default);
        var store = new SqlServerChunkStore(Server + database, ollama.EmbeddingDimensions);
        await store.EnsureSchemaAsync(default);
        var embedder = OllamaClients.CreateEmbeddingGenerator(ollama);
        var ingested = await new IngestionService(store, embedder).IngestAsync(Path.Combine(RepoRoot(), "data", "kestrel-haul"), default);
        return (new Retriever(store, embedder, new RetrievalOptions(TopK: 5, MinScore: 0)), embedder, ingested.Chunks);
    }

    [EvaluationFact]
    public async Task Compare_TurkishRetrievalApproaches()
    {
        var questions = LoadQuestions();
        var nomicOptions = new OllamaOptions(BaseUrl, ChatModel, "nomic-embed-text", 768);
        var bgeOptions = new OllamaOptions(BaseUrl, ChatModel, "bge-m3", 1024);
        var chat = OllamaClients.CreateChatClient(nomicOptions);
        var rows = new List<Row>();
        var setupMs = new Dictionary<string, double>();
        int chunkCount;

        try
        {
            var sw = Stopwatch.StartNew();
            var nomic = await SetUpAsync(nomicOptions, "RagPlayground_Exp768");
            setupMs["nomic-embed-text"] = sw.Elapsed.TotalSeconds;
            sw.Restart();
            var bge = await SetUpAsync(bgeOptions, "RagPlayground_Exp1024");
            setupMs["bge-m3"] = sw.Elapsed.TotalSeconds;
            chunkCount = nomic.Chunks;

            // warm-up so model loading does not distort the timings
            await nomic.Retriever.RetrieveAsync("warm up", default);
            await bge.Retriever.RetrieveAsync("warm up", default);
            await TranslateAsync(chat, "ısınma turu");

            async Task Measure(string config, Retriever retriever, Func<Question, Task<(string Text, string? Translation, double ExtraMs)>> prepare)
            {
                foreach (var q in questions)
                {
                    var (text, translation, extraMs) = await prepare(q);
                    var watch = Stopwatch.StartNew();
                    var results = await retriever.RetrieveAsync(text, default);
                    watch.Stop();
                    var rank = q.ExpectedSource is null ? 0 : results.ToList().FindIndex(r => r.Chunk.SourcePath == q.ExpectedSource) + 1;
                    rows.Add(new Row(config, q.Id, q.ExpectedSource is not null, rank, results[0].Score, results[0].Chunk.SourcePath,
                        watch.Elapsed.TotalMilliseconds + extraMs, translation));
                }
            }

            await Measure("A0 nomic, English question", nomic.Retriever, q => Task.FromResult<(string, string?, double)>((q.En, null, 0)));
            await Measure("A nomic, Turkish question", nomic.Retriever, q => Task.FromResult<(string, string?, double)>((q.Tr, null, 0)));
            await Measure("B nomic, Turkish translated to English", nomic.Retriever, async q =>
            {
                var watch = Stopwatch.StartNew();
                var translated = await TranslateAsync(chat, q.Tr);
                return (translated, translated, watch.Elapsed.TotalMilliseconds);
            });
            await Measure("C bge-m3, Turkish question", bge.Retriever, q => Task.FromResult<(string, string?, double)>((q.Tr, null, 0)));
            await Measure("D bge-m3, English question", bge.Retriever, q => Task.FromResult<(string, string?, double)>((q.En, null, 0)));
        }
        finally
        {
            await DropAsync("RagPlayground_Exp768");
            await DropAsync("RagPlayground_Exp1024");
        }

        var report = BuildReport(rows, questions, setupMs, chunkCount);
        output.WriteLine(report);
        var path = Path.Combine(RepoRoot(), "docs", "experiments", "turkish-retrieval.md");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, report);
        Assert.NotEmpty(rows);
    }

    private static string BuildReport(List<Row> rows, List<Question> questions, Dictionary<string, double> setupSeconds, int chunks)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var answerable = questions.Count(q => q.ExpectedSource is not null);
        sb.AppendLine("# Experiment: retrieving English documents for Turkish questions");
        sb.AppendLine();
        sb.AppendLine($"Run: {DateTime.Now:yyyy-MM-dd HH:mm}. Dataset: 22 synthetic English documents, {chunks} chunks. " +
                      $"Questions: {answerable} answerable + {questions.Count - answerable} unrelated (`tests/RagPlayground.Tests/golden-questions.json`; Turkish versions written by Claude, not yet reviewed by a native speaker).");
        sb.AppendLine($"Models: nomic-embed-text (768 dims), bge-m3 (1024 dims), translation with {ChatModel}. Search: exact cosine, top 5, no score threshold. " +
                      $"Ingestion time incl. model load: nomic {setupSeconds["nomic-embed-text"].ToString("F1", inv)}s, bge-m3 {setupSeconds["bge-m3"].ToString("F1", inv)}s.");
        sb.AppendLine();
        sb.AppendLine("## Summary");
        sb.AppendLine();
        sb.AppendLine("| Approach | hit@1 | hit@3 | hit@5 | lowest top-1 score (answerable) | highest top-1 score (unrelated) | gap | at midpoint threshold: kept / rejected | avg ms per question |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var group in rows.GroupBy(r => r.Config))
        {
            var ans = group.Where(r => r.Answerable).ToList();
            var unr = group.Where(r => !r.Answerable).ToList();
            var lowest = ans.Min(r => r.Top1Score);
            var highest = unr.Max(r => r.Top1Score);
            var gap = lowest - highest;
            var mid = (lowest + highest) / 2;
            var kept = ans.Count(r => r.Top1Score >= mid);
            var rejected = unr.Count(r => r.Top1Score < mid);
            sb.AppendLine($"| {group.Key} | {ans.Count(r => r.Rank == 1)}/{ans.Count} | {ans.Count(r => r.Rank is >= 1 and <= 3)}/{ans.Count} | " +
                          $"{ans.Count(r => r.Rank is >= 1 and <= 5)}/{ans.Count} | {lowest.ToString("F3", inv)} | {highest.ToString("F3", inv)} | " +
                          $"{gap.ToString("+0.000;-0.000", inv)} | {(gap > 0 ? $"{mid.ToString("F3", inv)}: {kept}/{ans.Count} / {rejected}/{unr.Count}" : "no separating threshold")} | {group.Average(r => r.Ms).ToString("F0", inv)} |");
        }
        sb.AppendLine();
        sb.AppendLine("hit@k: the expected document is among the first k chunks. A positive gap means a single score threshold can separate answerable from unrelated questions.");
        sb.AppendLine();
        sb.AppendLine("## Per question (rank of the expected document, 0 = not in top 5; top-1 score)");
        sb.AppendLine();
        foreach (var group in rows.GroupBy(r => r.Config))
        {
            sb.AppendLine($"### {group.Key}");
            sb.AppendLine();
            sb.AppendLine("| Question | rank | top-1 score | top-1 document | ms |" + (group.Any(r => r.Translation is not null) ? " translation |" : ""));
            sb.AppendLine("|---|---|---|---|---|" + (group.Any(r => r.Translation is not null) ? "---|" : ""));
            foreach (var r in group)
                sb.AppendLine($"| {r.Id}{(r.Answerable ? "" : " (unrelated)")} | {(r.Answerable ? r.Rank.ToString(inv) : "-")} | {r.Top1Score.ToString("F3", inv)} | {r.Top1Source} | {r.Ms.ToString("F0", inv)} |" +
                              (r.Translation is not null ? $" {r.Translation.ReplaceLineEndings(" ").Replace("|", "/")} |" : ""));
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
