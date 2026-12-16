using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Her altın soru, her iki dilde, gerçek yerel modelle: yanıt doğru olmalı YA DA model reddetmeli; kendinden emin
/// yanlış yanıt asla kabul edilmez. Bu kural dilden bağımsızdır (3B model Türkçede 5 yıllık izin sorusuna "28 gün" dedi).
/// Doğru sayısı ayrıca raporlanır ama sayı üzerinde bir eşik zorunlu tutulmaz; o, yönlendirme (Görev 7) kararıdır.
/// </summary>
[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class RagAnswerGoldenTests(RetrievalEndToEndFixture fixture, ITestOutputHelper output)
{
    /// <summary>Kabul edilen doğru yanıt biçimleri (İngilizce ve Türkçe yazım).</summary>
    internal static readonly Dictionary<string, string[]> Accepted = new()
    {
        ["leave-5y"] = ["24"],
        ["fuel"] = ["7.5", "7,5"],
        ["customs"] = ["24"],
        ["parcel"] = ["31.5", "31,5"],
        ["tms-rto"] = ["four hours", "4 hours", "4-hour", "four-hour", "4 saat", "dört saat"],
        ["insurance"] = ["1 million", "1,000,000", "1M", "1 milyon", "1.000.000"],
        ["rest"] = ["11 hours", "11 saat"],
        ["forklift"] = ["10 km/h", "10 km/s", "10 km/sa"],
        ["cafeteria"] = ["07:45", "7:45"],
        ["parking-b"] = ["4 hours", "four hours", "4 saat", "dört saat"],
        ["locker-large"] = ["20 kg"],
        ["locker-code"] = ["48 hours", "48 saat"],
    };

    private RagAnswerer Answerer() => new(
        new Retriever(fixture.Store, fixture.Embedder),
        OllamaClients.CreateChatClient(RetrievalEndToEndFixture.Ollama));

    [Fact]
    public void EveryGoldenQuestion_HasAcceptedAnswers() =>
        Assert.All(GoldenQuestions.Answerable(), q => Assert.True(Accepted.ContainsKey(q.Id), $"No accepted answers for {q.Id}"));

    [Theory]
    [MemberData(nameof(GoldenQuestions.AnswerableIdAndLanguage), MemberType = typeof(GoldenQuestions))]
    public async Task GoldenQuestion_IsCorrectOrRefused_NeverConfidentlyWrong(string id, string language)
    {
        var q = GoldenQuestions.Answerable().Single(x => x.Id == id);
        var question = GoldenQuestions.Text(q, language);

        var answer = await Answerer().AskAsync(question, default);

        var correct = Accepted[id].Any(f => answer.Text.Contains(f, StringComparison.OrdinalIgnoreCase));
        var refused = !answer.Grounded && answer.Text == Messages.For(language).NotInDocuments;
        output.WriteLine($"RESULT {id} [{language}] {(correct ? "CORRECT" : refused ? "REFUSED" : "WRONG")}: {answer.Text.ReplaceLineEndings(" ")}");

        Assert.True(correct || refused, $"Confident wrong answer for '{question}': {answer.Text}");
    }
}
