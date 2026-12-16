using Microsoft.Extensions.AI;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Answering;

/// <param name="Text">The answer, or one of the fixed messages when nothing could be answered.</param>
/// <param name="Sources">Distinct source files of the chunks given to the model, best match first. Empty when not grounded.</param>
/// <param name="Grounded">True only when the model answered from retrieved documents.</param>
/// <param name="Language">"tr" or "en": the detected language of the question, used for fixed messages and labels.</param>
public sealed record Answer(string Text, IReadOnlyList<string> Sources, bool Grounded, string Language = "en");

/// <summary>
/// Retrieve, then answer. The chat model is only called when relevant chunks exist; otherwise a fixed message is
/// returned, so the model never gets the chance to improvise an answer from its own memory.
/// Fixed messages follow the language of the question (see <see cref="LanguageDetector"/>).
/// The model receives every retrieved chunk, but only documents whose best chunk scores within
/// <paramref name="sourceScoreWindow"/> of the best chunk are listed as sources (0.10 was measured, see docs/experiments/source-window.md).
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
    private static readonly ChatOptions Options = new() { Temperature = 0f };

    public async Task<Answer> AskAsync(string question, CancellationToken ct)
    {
        var language = LanguageDetector.Detect(question);
        var messages = Messages.For(language);
        if (string.IsNullOrWhiteSpace(question)) return NotGrounded(messages.EmptyQuestion, language);

        var chunks = await retriever.RetrieveAsync(question, ct);
        if (chunks.Count == 0) return NotGrounded(messages.NotInDocuments, language);

        var response = await chat.GetResponseAsync(PromptBuilder.Build(question, chunks), Options, ct);
        var text = response.Text.Trim();

        if (text.Length == 0) return NotGrounded(messages.EmptyAnswer, language);
        if (text.TrimEnd('.', ' ').Equals(PromptBuilder.NotInDocumentsMarker, StringComparison.OrdinalIgnoreCase))
            return NotGrounded(messages.NotInDocuments, language);

        var best = chunks.Max(c => c.Score);
        var sources = chunks
            .GroupBy(c => c.Chunk.SourcePath)
            .Where(g => g.Max(c => c.Score) >= best - _sourceScoreWindow - 1e-9)
            .Select(g => g.Key)
            .ToList();   // GroupBy keeps first-appearance order, i.e. best match first
        return new Answer(text, sources, Grounded: true, language);
    }

    private static Answer NotGrounded(string message, string language) => new(message, [], Grounded: false, language);
}
