using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;
using RagPlayground.Tests.Integration;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Evaluation;

/// <summary>
/// Türkçe belgeler Türkçe sorular için sorunu çözer mi? Aynı 8 Türkçe soru iki derlemde sorulur:
///   EN: 22 İngilizce belge (mevcut veri seti)
///   TR: yanıtların bulunduğu 8 belge Türkçeye çevrilmiş (data/kestrel-haul-tr), diğer 14 belge İngilizce kalır (dikkat dağıtıcı)
/// Her soru 3 kez yanıtlanır. Çalıştırma: RAG_RUN_EVAL=1 dotnet test --filter TurkishDocumentsExperiment.
/// docs/experiments/turkish-documents.md dosyasını yazar. Geçici veritabanları sonunda silinir.
/// </summary>
public class TurkishDocumentsExperiment(ITestOutputHelper output)
{
    internal const string Server = @"Server=localhost\SQL2025;Integrated Security=True;TrustServerCertificate=True;Database=";
    private const int Runs = 3;

    internal static async Task DropAsync(string database)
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

    internal static string MergedFolder(string repo)
    {
        var target = Path.Combine(Path.GetTempPath(), "rag-tr-docs-" + Guid.NewGuid().ToString("N"));
        var english = Path.Combine(repo, "data", "kestrel-haul");
        var turkish = Path.Combine(repo, "data", "kestrel-haul-tr");
        foreach (var file in Directory.EnumerateFiles(english, "*.md", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(english, file);
            var translated = Path.Combine(turkish, relative);
            var dest = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(File.Exists(translated) ? translated : file, dest);
        }
        return target;
    }

    private sealed record Outcome(string Corpus, string Id, int Rank, double Top, string[] Results);

    [EvaluationFact]
    public async Task Measure_TurkishQuestions_OnEnglishAndTurkishDocuments()
    {
        var repo = GoldenQuestions.RepoRoot();
        var ollama = new OllamaOptions("http://127.0.0.1:11434", "llama3.2:3b", "bge-m3", 1024);
        var embedder = OllamaClients.CreateEmbeddingGenerator(ollama);
        var chat = OllamaClients.CreateChatClient(ollama);
        var merged = MergedFolder(repo);
        var corpora = new (string Name, string Db, string Folder)[]
        {
            ("EN", "RagPlayground_Exp_DocsEn", Path.Combine(repo, "data", "kestrel-haul")),
            ("TR", "RagPlayground_Exp_DocsTr", merged),
        };
        var outcomes = new List<Outcome>();
        try
        {
            foreach (var (name, db, folder) in corpora)
            {
                await DropAsync(db);
                var store = new SqlServerChunkStore(Server + db, 1024);
                await store.EnsureSchemaAsync(default);
                await new IngestionService(store, embedder, 800, 100).IngestAsync(folder, default);

                var probe = new Retriever(store, embedder, new RetrievalOptions(TopK: 10, MinScore: 0));
                var answerer = new RagAnswerer(new Retriever(store, embedder), chat);
                foreach (var q in GoldenQuestions.Answerable())
                {
                    var hits = await probe.RetrieveAsync(q.Tr, default);
                    var rank = hits.Select((h, i) => (h, i)).Where(x => x.h.Chunk.SourcePath == q.ExpectedSource).Select(x => x.i + 1).DefaultIfEmpty(0).First();
                    var results = new List<string>();
                    for (var i = 0; i < Runs; i++)
                    {
                        var a = await answerer.AskAsync(q.Tr, default);
                        var correct = RagAnswerGoldenTests.Accepted[q.Id].Any(f => a.Text.Contains(f, StringComparison.OrdinalIgnoreCase));
                        var refused = !a.Grounded && a.Text == Messages.Turkish.NotInDocuments;
                        results.Add((correct ? "CORRECT" : refused ? "REFUSED" : "WRONG") + ": " + a.Text.ReplaceLineEndings(" "));
                    }
                    outcomes.Add(new Outcome(name, q.Id, rank, hits.Count > 0 ? hits[0].Score : 0, results.ToArray()));
                }
            }
        }
        finally
        {
            foreach (var c in corpora) await DropAsync(c.Db);
            Directory.Delete(merged, true);
        }

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# Experiment: do Turkish documents help Turkish questions?");
        sb.AppendLine();
        sb.AppendLine($"Run: {DateTime.Now:yyyy-MM-dd HH:mm}. bge-m3 for retrieval, llama3.2:3b for answers (temperature 0), TopK 4, MinScore 0.45. " +
                      $"The same 8 Turkish golden questions, each answered {Runs} times. EN = 22 English documents. " +
                      "TR = the 8 documents that hold the answers translated to Turkish by Claude (data/kestrel-haul-tr, not reviewed by a native speaker); the other 14 documents stay English as distractors.");
        sb.AppendLine();
        sb.AppendLine("| Corpus | expected document rank 1 (of 8) | answers CORRECT | REFUSED | WRONG | (of 24 answers) |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var name in new[] { "EN", "TR" })
        {
            var o = outcomes.Where(x => x.Corpus == name).ToList();
            int Count(string p) => o.SelectMany(x => x.Results).Count(r => r.StartsWith(p, StringComparison.Ordinal));
            sb.AppendLine($"| {name} | {o.Count(x => x.Rank == 1)} | {Count("CORRECT")} | {Count("REFUSED")} | {Count("WRONG")} | |");
        }
        sb.AppendLine();
        sb.AppendLine("## Per question");
        sb.AppendLine();
        foreach (var o in outcomes.OrderBy(x => x.Id).ThenBy(x => x.Corpus))
            sb.AppendLine($"- **{o.Id} [{o.Corpus}]** rank {o.Rank}, top score {o.Top.ToString("F3", inv)}: " +
                          string.Join(" | ", o.Results.Select(r => r.Length > 90 ? r[..90] : r)));
        var report = sb.ToString();
        output.WriteLine(report);
        File.WriteAllText(Path.Combine(repo, "docs", "experiments", "turkish-documents.md"), report);
    }
}
