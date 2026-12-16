using Microsoft.Extensions.AI;
using RagPlayground.Core.Routing;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Answering;

/// <param name="Text">Yanıt; hiçbir şey yanıtlanamadıysa sabit mesajlardan biri.</param>
/// <param name="Sources">Modele verilen parçaların benzersiz kaynak dosyaları, en iyi eşleşme önce. Belgeye dayanmıyorsa boş.</param>
/// <param name="Grounded">Yalnızca model getirilen belgelere dayanarak yanıt verdiyse true.</param>
/// <param name="Route">Yanıtı hangi modelin ürettiği ve nedeni (yönlendiren istemci bildirdiyse); model çağrılmadıysa null.</param>
/// <param name="Language">"tr" veya "en": sorunun tespit edilen dili; sabit mesajlar ve etiketler için kullanılır.</param>
public sealed record Answer(string Text, IReadOnlyList<string> Sources, bool Grounded, string Language = "en", RoutingDecision? Route = null);

/// <summary>
/// Önce getir, sonra yanıtla. Sohbet modeli yalnızca alakalı parça varsa çağrılır; yoksa sabit bir mesaj
/// döndürülür, böylece model kendi hafızasından uydurma yapma fırsatı bulamaz.
/// Sabit mesajlar sorunun diline uyar (bkz. <see cref="LanguageDetector"/>).
/// Model getirilen her parçayı alır, ancak kaynak olarak yalnızca en iyi parçası genel en iyi parçanın skoruna
/// <paramref name="sourceScoreWindow"/> kadar yakın olan belgeler listelenir (0.10 ölçülerek seçildi, bkz. docs/experiments/source-window.md).
/// </summary>
public sealed class RagAnswerer(Retriever retriever, IChatClient chat, double sourceScoreWindow = 0.10)
{
    public const string EmptyQuestionMessage = "Please enter a question.";
    public const string NotInDocumentsMessage = "I could not find this information in the documents.";
    public const string EmptyAnswerMessage = "The model returned an empty answer. Please try again.";

    private readonly double _sourceScoreWindow = sourceScoreWindow >= 0
        ? sourceScoreWindow
        : throw new ArgumentOutOfRangeException(nameof(sourceScoreWindow), "The window cannot be negative.");

    // Temperature 0: same question and same documents should give (nearly) the same answer.

    public async Task<Answer> AskAsync(string question, CancellationToken ct)
    {
        var language = LanguageDetector.Detect(question);
        var messages = Messages.For(language);
        if (string.IsNullOrWhiteSpace(question)) return NotGrounded(messages.EmptyQuestion, language);

        var chunks = await retriever.RetrieveAsync(question, ct);
        if (chunks.Count == 0) return NotGrounded(messages.NotInDocuments, language);

        var response = await chat.GetResponseAsync(PromptBuilder.Build(question, chunks),
            new ChatRoutingContext(question, chunks).ApplyTo(new ChatOptions { Temperature = 0f }), ct);
        var text = response.Text.Trim();
        var route = response.AdditionalProperties is { } props && props.TryGetValue(ChatRoutingContext.DecisionKey, out var d) ? d as RoutingDecision : null;

        if (text.Length == 0) return NotGrounded(messages.EmptyAnswer, language, route);
        if (text.TrimEnd('.', ' ').Equals(PromptBuilder.NotInDocumentsMarker, StringComparison.OrdinalIgnoreCase))
            return NotGrounded(messages.NotInDocuments, language, route);

        var best = chunks.Max(c => c.Score);
        var sources = chunks
            .GroupBy(c => c.Chunk.SourcePath)
            .Where(g => g.Max(c => c.Score) >= best - _sourceScoreWindow - 1e-9)
            .Where(g => route is null || !route.WithheldSources.Contains(g.Key, StringComparer.OrdinalIgnoreCase))   // never seen by the model
            .Select(g => g.Key)
            .ToList();   // GroupBy keeps first-appearance order, i.e. best match first
        return new Answer(text, sources, Grounded: true, language, route);
    }

    private static Answer NotGrounded(string message, string language, RoutingDecision? route = null) => new(message, [], Grounded: false, language, route);
}
