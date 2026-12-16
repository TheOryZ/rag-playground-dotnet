using System.Globalization;
using System.Text;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Evaluation;

/// <summary>
/// Eş anlamlı kelimelerle sorulan sorular doğru parçayı bulur mu? Türkçe derlemde (8 çevrilmiş belge + 14 İngilizce) her soru
/// belgedeki kelimelerle (Plain) ve eş anlamlılarla (Synonym) sorulur; sıra, skor ve yanıt karşılaştırılır.
/// Çalıştırma: RAG_RUN_EVAL=1 dotnet test --filter SynonymExperiment. docs/experiments/turkish-synonyms.md dosyasını yazar.
/// </summary>
public class SynonymExperiment(ITestOutputHelper output)
{
    private const string Db = "RagPlayground_Exp_Synonyms";

    [EvaluationFact]
    public async Task Measure_SynonymQuestions()
    {
        var repo = GoldenQuestions.RepoRoot();
        var ollama = new OllamaOptions("http://127.0.0.1:11434", "llama3.2:3b", "bge-m3", 1024);
        var embedder = OllamaClients.CreateEmbeddingGenerator(ollama);
        var merged = TurkishDocumentsExperiment.MergedFolder(repo);
        var all = new Dictionary<string, List<(SynonymQuestions.Item Q, int PlainRank, double PlainScore, int SynRank, double SynScore, double SynTop, string Answer)>>();
        try
        {
          foreach (var variant in new[] { "no glossary", "with glossary" })
          {
            var rows = new List<(SynonymQuestions.Item Q, int PlainRank, double PlainScore, int SynRank, double SynScore, double SynTop, string Answer)>();
            all[variant] = rows;
            var folder = merged;
            if (variant == "with glossary")
            {
                folder = merged + "-g";
                Directory.CreateDirectory(folder);
                foreach (var f in Directory.EnumerateFiles(merged, "*.md", SearchOption.AllDirectories))
                {
                    var dest = Path.Combine(folder, Path.GetRelativePath(merged, f));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(f, dest);
                }
                Directory.CreateDirectory(Path.Combine(folder, "glossary"));
                File.Copy(Path.Combine(repo, "data", "kestrel-haul-tr", "glossary", "terms.md"), Path.Combine(folder, "glossary", "terms.md"));
            }
            await TurkishDocumentsExperiment.DropAsync(Db);
            var store = new SqlServerChunkStore(TurkishDocumentsExperiment.Server + Db, 1024);
            await store.EnsureSchemaAsync(default);
            await new IngestionService(store, embedder, 800, 100).IngestAsync(folder, default);

            var probe = new Retriever(store, embedder, new RetrievalOptions(TopK: 10, MinScore: 0));
            var answerer = new RagAnswerer(new Retriever(store, embedder), OllamaClients.CreateChatClient(ollama));

            async Task<(int Rank, double Score, double Top)> Probe(string question, string source)
            {
                var hits = await probe.RetrieveAsync(question, default);
                var rank = hits.Select((h, i) => (h, i)).Where(x => x.h.Chunk.SourcePath == source).Select(x => x.i + 1).DefaultIfEmpty(0).First();
                var score = hits.Where(h => h.Chunk.SourcePath == source).Select(h => h.Score).DefaultIfEmpty(0).Max();
                return (rank, score, hits.Count > 0 ? hits[0].Score : 0);
            }

            foreach (var q in SynonymQuestions.All)
            {
                var plain = await Probe(q.Plain, q.Source);
                var syn = await Probe(q.Synonym, q.Source);
                var a = await answerer.AskAsync(q.Synonym, default);
                var verdict = q.Facts.Any(f => a.Text.Contains(f, StringComparison.OrdinalIgnoreCase)) ? "CORRECT"
                    : !a.Grounded ? "REFUSED" : "WRONG";
                rows.Add((q, plain.Rank, plain.Score, syn.Rank, syn.Score, syn.Top, $"{verdict}: {a.Text.ReplaceLineEndings(" ")}"));
            }
            if (folder != merged) Directory.Delete(folder, true);
          }
        }
        finally
        {
            await TurkishDocumentsExperiment.DropAsync(Db);
            Directory.Delete(merged, true);
        }

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# Experiment: synonyms in Turkish questions");
        sb.AppendLine();
        sb.AppendLine($"Run: {DateTime.Now:yyyy-MM-dd HH:mm}. bge-m3 (retrieval), llama3.2:3b (one answer per synonym question), TopK 4, MinScore 0.45. " +
                      "Corpus: the 8 Turkish documents + 14 English ones. Each question is asked with the document's own words (Plain) and with synonyms (Synonym). " +
                      "Rank = position of the expected document among 10 retrieved chunks (0 = not in the top 10); score = best chunk of the expected document. " +
                      "The synonym wording was written by Claude, so it may not be what real users say.");
        sb.AppendLine();
        sb.AppendLine("| | Plain | Synonym | Synonym + glossary document |");
        sb.AppendLine("|---|---|---|---|");
        var n = all["no glossary"]; var g = all["with glossary"];
        sb.AppendLine($"| expected document rank 1 (of {n.Count}) | {n.Count(r => r.PlainRank == 1)} | {n.Count(r => r.SynRank == 1)} | {g.Count(r => r.SynRank == 1)} |");
        sb.AppendLine($"| expected document in top 4 (the model sees these) | {n.Count(r => r.PlainRank is >= 1 and <= 4)} | {n.Count(r => r.SynRank is >= 1 and <= 4)} | {g.Count(r => r.SynRank is >= 1 and <= 4)} |");
        sb.AppendLine($"| expected score above MinScore 0.45 | {n.Count(r => r.PlainScore >= 0.45)} | {n.Count(r => r.SynScore >= 0.45)} | {g.Count(r => r.SynScore >= 0.45)} |");
        sb.AppendLine($"| average score of the expected document | {n.Average(r => r.PlainScore).ToString("F3", inv)} | {n.Average(r => r.SynScore).ToString("F3", inv)} | {g.Average(r => r.SynScore).ToString("F3", inv)} |");
        sb.AppendLine($"| answers correct / refused / wrong | | {n.Count(r => r.Answer.StartsWith("CORRECT"))} / {n.Count(r => r.Answer.StartsWith("REFUSED"))} / {n.Count(r => r.Answer.StartsWith("WRONG"))} | {g.Count(r => r.Answer.StartsWith("CORRECT"))} / {g.Count(r => r.Answer.StartsWith("REFUSED"))} / {g.Count(r => r.Answer.StartsWith("WRONG"))} |");
        sb.AppendLine();
        sb.AppendLine("The glossary (data/kestrel-haul-tr/glossary/terms.md) was written with exactly the synonyms that are tested, so its column is a best case: a real glossary will not cover every synonym users choose.");
        sb.AppendLine();
        sb.AppendLine("## Per question (synonym wording, without / with glossary)");
        sb.AppendLine();
        for (var k = 0; k < n.Count; k++)
            sb.AppendLine($"- **{n[k].Q.Id}** ({n[k].Q.Swap}): plain rank {n[k].PlainRank} / {n[k].PlainScore.ToString("F3", inv)}; synonym rank {n[k].SynRank} / {n[k].SynScore.ToString("F3", inv)} -> {n[k].Answer}; " +
                          $"with glossary rank {g[k].SynRank} / {g[k].SynScore.ToString("F3", inv)} -> {g[k].Answer}");
        var report = sb.ToString();
        output.WriteLine(report);
        File.WriteAllText(Path.Combine(repo, "docs", "experiments", "turkish-synonyms.md"), report);
    }
}
