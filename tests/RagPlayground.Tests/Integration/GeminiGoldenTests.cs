using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Aynı 16 altın soru (8 İngilizce + 8 Türkçe), bu kez doğrudan Gemini ile (yönlendirme yok): yerel modelle (16'da 9 doğru) karşılaştırmak içindir.
/// Anahtar yoksa atlanır. Bulut modelinin de "doğru ya da reddet, asla yanlış" kuralını sağlaması gerekir.
/// </summary>
[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class GeminiGoldenTests(RetrievalEndToEndFixture fixture, ITestOutputHelper output)
{
    /// <summary>
    /// Ücretsiz katmanın dakika başına istek sınırı (ve geçici 429/503 hataları) testi yanlışlıkla kırmasın: en çok 3 deneme, aralarında bekleme.
    /// Yalnızca istisna (ağ/kota) yeniden denenir; yanlış yanıt asla yeniden denenmez.
    /// </summary>
    private static async Task<Answer> AskWithRetryAsync(RagAnswerer answerer, string question)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await answerer.AskAsync(question, default); }
            catch (Exception) when (attempt < 3) { await Task.Delay(TimeSpan.FromSeconds(20)); }
        }
    }

    [GeminiTheory]
    [MemberData(nameof(GoldenQuestions.AnswerableIdAndLanguage), MemberType = typeof(GoldenQuestions))]
    public async Task GoldenQuestion_OnGemini_IsCorrectOrRefused_NeverConfidentlyWrong(string id, string language)
    {
        using var chat = GeminiClients.CreateChatClient(GeminiTestKey.Options());
        var answerer = new RagAnswerer(new Retriever(fixture.Store, fixture.Embedder), chat);
        var q = GoldenQuestions.Answerable().Single(x => x.Id == id);
        var question = GoldenQuestions.Text(q, language);

        var answer = await AskWithRetryAsync(answerer, question);

        var correct = RagAnswerGoldenTests.Accepted[id].Any(f => answer.Text.Contains(f, StringComparison.OrdinalIgnoreCase));
        var refused = !answer.Grounded && answer.Text == Messages.For(language).NotInDocuments;
        output.WriteLine($"RESULT {id} [{language}] {(correct ? "CORRECT" : refused ? "REFUSED" : "WRONG")}: {answer.Text.ReplaceLineEndings(" ")}");
        Assert.True(correct || refused, $"Confident wrong answer for '{question}': {answer.Text}");
    }
}

public sealed class GeminiTheoryAttribute : TheoryAttribute
{
    public GeminiTheoryAttribute()
    {
        if (GeminiTestKey.Get() is null) Skip = "RAG_Gemini__ApiKey is not set.";
    }
}
