using Microsoft.Extensions.AI;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// ADR-0006 başarı ölçütü: bugün DOĞRU olan gerçek cevapların hiçbiri kanıt kontrolünden (<see cref="GroundingCheck"/>) yanlış alarmla
/// reddedilmemeli. Ham model cevabı yakalanır (RagAnswerer reddedince metin görünmez), doğru olanlar için kontrol çalıştırılır.
/// Kontrolün gerçekten desteksiz bulduğu (doğru olmayan) cevaplar yalnızca raporlanır: bu, kontrolün işe yaradığı durumdur.
/// </summary>
[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class GroundingFalsePositiveTests(RetrievalEndToEndFixture fixture, ITestOutputHelper output)
{
    [Theory]
    [MemberData(nameof(GoldenQuestions.AnswerableIdAndLanguage), MemberType = typeof(GoldenQuestions))]
    public async Task CorrectLocalAnswers_PassTheGroundingCheck(string id, string language)
    {
        using var recorder = new RecordingChatClient(OllamaClients.CreateChatClient(RetrievalEndToEndFixture.Ollama));
        await CheckAsync(recorder, id, language, "local");
    }

    [GeminiTheory]
    [MemberData(nameof(GoldenQuestions.AnswerableIdAndLanguage), MemberType = typeof(GoldenQuestions))]
    public async Task CorrectGeminiAnswers_PassTheGroundingCheck(string id, string language)
    {
        using var recorder = new RecordingChatClient(GeminiClients.CreateChatClient(GeminiTestKey.Options()));
        await CheckAsync(recorder, id, language, "gemini");
    }

    private async Task CheckAsync(RecordingChatClient recorder, string id, string language, string model)
    {
        var q = GoldenQuestions.Answerable().Single(x => x.Id == id);
        var question = GoldenQuestions.Text(q, language);
        var chunks = await new Retriever(fixture.Store, fixture.Embedder).RetrieveAsync(question, default);
        var answerer = new RagAnswerer(new Retriever(fixture.Store, fixture.Embedder), recorder);

        for (var attempt = 1; ; attempt++)
        {
            try { await answerer.AskAsync(question, default); break; }
            catch (Exception) when (attempt < 3 && model == "gemini") { await Task.Delay(TimeSpan.FromSeconds(20)); }
        }

        var raw = recorder.LastText;
        var correct = RagAnswerGoldenTests.Accepted[id].Any(f => raw.Contains(f, StringComparison.OrdinalIgnoreCase));
        var check = GroundingCheck.Verify(raw, question, chunks);
        output.WriteLine($"CHECK {model} {id} [{language}] {(correct ? "correct" : "other")} / {(check.Supported ? "supported" : "UNSUPPORTED " + string.Join(",", check.UnsupportedValues))}: {raw.ReplaceLineEndings(" ")}");

        if (correct) Assert.True(check.Supported, $"False alarm: a correct answer was judged unsupported ({string.Join(", ", check.UnsupportedValues)}): {raw}");
    }

    private sealed class RecordingChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        public string LastText { get; private set; } = "";

        public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken);
            LastText = response.Text.Trim();
            return response;
        }
    }
}
