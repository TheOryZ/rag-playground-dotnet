using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Evaluation;

/// <summary>
/// Yerel 3B model Word/PDF'ten gelen tablo sorularını reddediyor ("park bölgesi B kaç saat?"). Hipotez: sorun modelin markdown tablosunu
/// okuyamaması; satırı cümle gibi vermek ("Zone: B; Maximum stay: 4 hours") işe yarar. İki biçimi aynı parçalarla, aynı modelle karşılaştırır.
/// Kalıcı veritabanını okur (veri seti yüklenmiş olmalı), hiçbir şeyi değiştirmez.
/// Çalıştırma: RAG_RUN_EVAL=1 dotnet test --filter TableFormatExperiment. docs/experiments/table-format.md dosyasını yazar.
/// </summary>
public class TableFormatExperiment(ITestOutputHelper output)
{
    private const int Runs = 3;
    private static readonly string[] Ids = ["parking-b", "locker-large", "cafeteria"];   // two table questions and one plain-text control

    /// <summary>"| Zone | Max |" + "| --- | --- |" + "| B | 4 h |" -> "Zone: B; Max: 4 h."  Markdown-dışı satırlar olduğu gibi kalır.</summary>
    internal static string RowsAsSentences(string content)
    {
        var lines = content.Split('\n');
        var output = new List<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (!IsRow(lines[i]) || i + 1 >= lines.Length || !Separator().IsMatch(lines[i + 1])) { output.Add(lines[i]); continue; }

            var headers = Cells(lines[i]);
            for (i += 2; i < lines.Length && IsRow(lines[i]); i++)
            {
                var cells = Cells(lines[i]);
                output.Add(string.Join("; ", cells.Select((c, k) => $"{(k < headers.Count ? headers[k] : "")}: {c}")) + ".");
            }
            i--;
        }
        return string.Join("\n", output);
    }

    private static bool IsRow(string line) => line.TrimStart().StartsWith('|');
    private static List<string> Cells(string line) => line.Trim().Trim('|').Split('|').Select(c => c.Trim().Replace("\\", "")).ToList();

    private static readonly Regex SeparatorLine = new(@"^\s*\|(\s*:?-{3,}:?\s*\|)+\s*$");
    private static Regex Separator() => SeparatorLine;

    [EvaluationFact]
    public async Task Measure_TableFormat()
    {
        var connection = Environment.GetEnvironmentVariable("RAG_EVAL_SQL")
            ?? @"Server=localhost\SQL2025;Database=RagPlayground;Integrated Security=True;TrustServerCertificate=True";
        var ollama = new OllamaOptions("http://127.0.0.1:11434", "llama3.2:3b", "bge-m3", 1024);
        var retriever = new Retriever(new SqlServerChunkStore(connection, 1024), OllamaClients.CreateEmbeddingGenerator(ollama));
        using var chat = OllamaClients.CreateChatClient(ollama);

        var rows = new List<(string Label, int MarkdownCorrect, int MarkdownRefused, int MarkdownWrong, int SentenceCorrect, int SentenceRefused, int SentenceWrong, string Sample)>();
        foreach (var id in Ids)
            foreach (var language in new[] { "en", "tr" })
            {
                var q = GoldenQuestions.Answerable().Single(x => x.Id == id);
                var question = GoldenQuestions.Text(q, language);
                var chunks = await retriever.RetrieveAsync(question, default);
                Assert.NotEmpty(chunks);   // the persistent database must contain the dataset

                var asSentences = chunks.Select(c => c with { Chunk = c.Chunk with { Content = RowsAsSentences(c.Chunk.Content) } }).ToList();
                var markdown = await Score(chat, question, chunks, id);
                var sentences = await Score(chat, question, asSentences, id);
                rows.Add(($"{id} [{language}]", markdown.Correct, markdown.Refused, markdown.Wrong, sentences.Correct, sentences.Refused, sentences.Wrong,
                    asSentences.FirstOrDefault(c => c.Chunk.SourcePath == q.ExpectedSource)?.Chunk.Content.ReplaceLineEndings(" / ") ?? "(expected document not retrieved)"));
            }

        var sb = new StringBuilder();
        sb.AppendLine("# Experiment: tables as markdown or as sentences");
        sb.AppendLine();
        sb.AppendLine($"Run: {DateTime.Now:yyyy-MM-dd HH:mm}. llama3.2:3b, temperature 0, {Runs} runs per cell, retrieval from the persistent database. " +
                      "Same chunks, only the table rows differ: `| B | 4 hours |` (markdown, as stored) against `Zone: B; Maximum stay: 4 hours.` (a sentence per row).");
        sb.AppendLine();
        sb.AppendLine("| Question | markdown: correct / refused / wrong | sentences: correct / refused / wrong |");
        sb.AppendLine("|---|---|---|");
        foreach (var r in rows)
            sb.AppendLine($"| {r.Label} | {r.MarkdownCorrect} / {r.MarkdownRefused} / {r.MarkdownWrong} | {r.SentenceCorrect} / {r.SentenceRefused} / {r.SentenceWrong} |");
        sb.AppendLine();
        sb.AppendLine($"Totals: markdown {rows.Sum(r => r.MarkdownCorrect)} correct, {rows.Sum(r => r.MarkdownRefused)} refused, {rows.Sum(r => r.MarkdownWrong)} wrong; " +
                      $"sentences {rows.Sum(r => r.SentenceCorrect)} correct, {rows.Sum(r => r.SentenceRefused)} refused, {rows.Sum(r => r.SentenceWrong)} wrong.");
        sb.AppendLine();
        sb.AppendLine("## Expected-document chunk as the model saw it (sentence format)");
        foreach (var r in rows) sb.AppendLine($"- **{r.Label}**: {r.Sample}");

        var path = Path.Combine(GoldenQuestions.RepoRoot(), "docs", "experiments", "table-format.md");
        await File.WriteAllTextAsync(path, sb.ToString());
        output.WriteLine(sb.ToString());
    }

    private static async Task<(int Correct, int Refused, int Wrong)> Score(IChatClient chat, string question, IReadOnlyList<RetrievedChunk> chunks, string id)
    {
        int correct = 0, refused = 0, wrong = 0;
        for (var run = 0; run < Runs; run++)
        {
            var text = (await chat.GetResponseAsync(PromptBuilder.Build(question, chunks), new ChatOptions { Temperature = 0f })).Text.Trim();
            if (text.TrimEnd('.', ' ').Equals(PromptBuilder.NotInDocumentsMarker, StringComparison.OrdinalIgnoreCase)) refused++;
            else if (Integration.RagAnswerGoldenTests.Accepted[id].Any(f => text.Contains(f, StringComparison.OrdinalIgnoreCase))) correct++;
            else wrong++;
        }
        return (correct, refused, wrong);
    }
}
