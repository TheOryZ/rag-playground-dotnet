using System.Globalization;
using System.Text;
using Microsoft.Extensions.AI;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Evaluation;

/// <summary>
/// "Kaynaklar" skor penceresinin genişliğini seçer: yalnızca en iyi parçaya bu kadar yakın skor alan belgeler listelenir.
/// Kalıcı veritabanını okur (veri seti, bge-m3, 1024 boyutla yüklenmiş olmalıdır); hiçbir şeyi değiştirmez.
/// Çalıştırma: RAG_RUN_EVAL=1 dotnet test --filter SourceWindowExperiment. docs/experiments/source-window.md dosyasını yazar.
/// </summary>
public class SourceWindowExperiment(ITestOutputHelper output)
{
    private static readonly double[] Windows = [0.03, 0.05, 0.08, 0.10, 0.15, 0.20];

    [EvaluationFact]
    public async Task Measure_SourceScoreWindow()
    {
        var connection = Environment.GetEnvironmentVariable("RAG_EVAL_SQL")
            ?? @"Server=localhost\SQL2025;Database=RagPlayground;Integrated Security=True;TrustServerCertificate=True";
        var ollama = new OllamaOptions("http://127.0.0.1:11434", "llama3.2:3b", "bge-m3", 1024);
        var retriever = new Retriever(new SqlServerChunkStore(connection, 1024), OllamaClients.CreateEmbeddingGenerator(ollama));

        var rows = new List<(string Label, double Best, double? Expected, List<(string Source, double Score)> Sources)>();
        foreach (var q in GoldenQuestions.Answerable())
            foreach (var lang in new[] { "en", "tr" })
            {
                var results = await retriever.RetrieveAsync(GoldenQuestions.Text(q, lang), default);
                Assert.NotEmpty(results);   // the persistent database must contain the dataset
                var sources = results.GroupBy(r => r.Chunk.SourcePath).Select(g => (g.Key, g.Max(r => r.Score)))
                    .OrderByDescending(s => s.Item2).ToList();
                var expected = sources.Where(s => s.Key == q.ExpectedSource).Select(s => (double?)s.Item2).FirstOrDefault();
                rows.Add(($"{q.Id} [{lang}]", sources[0].Item2, expected, sources));
            }

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# Experiment: width of the sources score window");
        sb.AppendLine();
        sb.AppendLine($"Run: {DateTime.Now:yyyy-MM-dd HH:mm}. bge-m3, TopK 4, MinScore 0.45, {rows.Count} answerable questions (8 English + 8 Turkish) on the persistent database. " +
                      "A document is listed as a source when its best chunk scores within the window of the best chunk overall.");
        sb.AppendLine();
        sb.AppendLine("| Window | expected document still listed | avg documents listed |");
        sb.AppendLine("|---|---|---|");
        sb.AppendLine($"| none (all retrieved) | {rows.Count(r => r.Expected is not null)}/{rows.Count} | {rows.Average(r => r.Sources.Count).ToString("F2", inv)} |");
        foreach (var w in Windows)
        {
            var included = rows.Count(r => r.Expected is not null && r.Expected >= r.Best - w);
            var listed = rows.Average(r => r.Sources.Count(s => s.Score >= r.Best - w));
            sb.AppendLine($"| {w.ToString("F2", inv)} | {included}/{rows.Count} | {listed.ToString("F2", inv)} |");
        }
        sb.AppendLine();
        sb.AppendLine("## Per question: best score, expected document's score, gap, and every document with its score");
        sb.AppendLine();
        foreach (var r in rows)
            sb.AppendLine($"- **{r.Label}**: best {r.Best.ToString("F3", inv)}, expected " +
                          (r.Expected is null ? "not retrieved" : $"{r.Expected.Value.ToString("F3", inv)} (gap {(r.Best - r.Expected.Value).ToString("F3", inv)})") +
                          $". Documents: {string.Join(", ", r.Sources.Select(s => $"{s.Source} {s.Score.ToString("F3", inv)}"))}");

        var report = sb.ToString();
        output.WriteLine(report);
        File.WriteAllText(Path.Combine(GoldenQuestions.RepoRoot(), "docs", "experiments", "source-window.md"), report);
    }
}
