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
    public static readonly string NotInDocumentsMessage = Messages.English.NotInDocuments;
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

        var (text, route) = await CallAsync(question, chunks, escalate: false, ct);

        if (text.Length == 0) return NotGrounded(messages.EmptyAnswer, language, route);
        if (IsNotInDocuments(text)) return NotGrounded(messages.NotInDocuments, language, route);

        if (!IsSupported(text, question, chunks, route))
        {
            // Rule 7 (ADR-0006): one retry on the hosted model, only for a local answer that is not sensitive.
            if (route is not { Target: ModelTarget.Local } || route.ReasonCode == SensitiveReason)
                return Unsupported(messages, language, route);

            var first = route;
            try { (text, route) = await CallAsync(question, chunks, escalate: true, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return Unsupported(messages, language, first); }

            if (text.Length == 0) return NotGrounded(messages.EmptyAnswer, language, route);
            if (IsNotInDocuments(text)) return NotGrounded(messages.NotInDocuments, language, route);
            if (!IsSupported(text, question, chunks, route)) return Unsupported(messages, language, route);
        }

        var best = chunks.Max(c => c.Score);
        var sources = chunks
            .GroupBy(c => c.Chunk.SourcePath)
            .Where(g => g.Max(c => c.Score) >= best - _sourceScoreWindow - 1e-9)
            .Where(g => route is null || !route.WithheldSources.Contains(g.Key, StringComparer.OrdinalIgnoreCase))   // never seen by the model
            .Select(g => Cite(g.Key, g.Where(c => c.Score >= best - _sourceScoreWindow - 1e-9), messages))
            .ToList();   // GroupBy keeps first-appearance order, i.e. best match first
        return new Answer(text, sources, Grounded: true, language, route);
    }

    /// <summary>"docs/a.pdf (p. 3, 5)": the pages of the document's chunks that are close to the best match; plain path when it has no pages.</summary>
    private static string Cite(string path, IEnumerable<RetrievedChunk> relevant, Messages messages)
    {
        var pages = relevant.Select(c => c.Chunk.Page).OfType<int>().Distinct().Order().ToList();
        return pages.Count == 0 ? path : $"{path} ({messages.PageLabel} {string.Join(", ", pages)})";
    }

    private const string SensitiveReason = "SENSITIVE_LOCAL";

    private async Task<(string Text, RoutingDecision? Route)> CallAsync(
        string question, IReadOnlyList<RetrievedChunk> chunks, bool escalate, CancellationToken ct)
    {
        var context = new ChatRoutingContext(question, chunks, PreviousAnswerUnsupported: escalate);
        var response = await chat.GetResponseAsync(PromptBuilder.Build(question, chunks),
            context.ApplyTo(new ChatOptions { Temperature = 0f }), ct);
        var route = response.AdditionalProperties is { } props && props.TryGetValue(ChatRoutingContext.DecisionKey, out var d) ? d as RoutingDecision : null;
        return (response.Text.Trim(), route);
    }

    private static bool IsNotInDocuments(string text) =>
        text.TrimEnd('.', ' ').Equals(PromptBuilder.NotInDocumentsMarker, StringComparison.OrdinalIgnoreCase);

    /// <summary>The answer is checked against the chunks the answering model actually saw (the hosted model never sees withheld ones).</summary>
    private static bool IsSupported(string text, string question, IReadOnlyList<RetrievedChunk> chunks, RoutingDecision? route)
    {
        var seen = route is null || route.WithheldSources.Count == 0
            ? chunks
            : chunks.Where(c => !route.WithheldSources.Contains(c.Chunk.SourcePath, StringComparer.OrdinalIgnoreCase)).ToList();
        return GroundingCheck.Verify(text, question, seen).Supported;
    }

    private static Answer Unsupported(Messages messages, string language, RoutingDecision? route) =>
        NotGrounded(messages.NotInDocuments, language, route is null ? null : new RoutingDecision(route.Target, "UNSUPPORTED_REFUSED"));

    private static Answer NotGrounded(string message, string language, RoutingDecision? route = null) => new(message, [], Grounded: false, language, route);
}
