using Microsoft.Extensions.AI;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Answering;

/// <param name="Text">The answer, or one of the fixed messages when nothing could be answered.</param>
/// <param name="Sources">Distinct source files of the chunks given to the model, best match first. Empty when not grounded.</param>
/// <param name="Grounded">True only when the model answered from retrieved documents.</param>
public sealed record Answer(string Text, IReadOnlyList<string> Sources, bool Grounded);

/// <summary>
/// Retrieve, then answer. The chat model is only called when relevant chunks exist; otherwise a fixed message is
/// returned, so the model never gets the chance to improvise an answer from its own memory.
/// </summary>
public sealed class RagAnswerer(Retriever retriever, IChatClient chat)
{
    public const string EmptyQuestionMessage = "Please enter a question.";
    public const string NotInDocumentsMessage = "I could not find this information in the documents.";
    public const string EmptyAnswerMessage = "The model returned an empty answer. Please try again.";

    // Temperature 0: same question and same documents should give (nearly) the same answer.
    private static readonly ChatOptions Options = new() { Temperature = 0f };

    public async Task<Answer> AskAsync(string question, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(question)) return NotGrounded(EmptyQuestionMessage);

        var chunks = await retriever.RetrieveAsync(question, ct);
        if (chunks.Count == 0) return NotGrounded(NotInDocumentsMessage);

        var response = await chat.GetResponseAsync(PromptBuilder.Build(question, chunks), Options, ct);
        var text = response.Text.Trim();

        if (text.Length == 0) return NotGrounded(EmptyAnswerMessage);
        if (text.TrimEnd('.', ' ').Equals(PromptBuilder.NotInDocumentsMarker, StringComparison.OrdinalIgnoreCase))
            return NotGrounded(NotInDocumentsMessage);

        var sources = chunks.Select(c => c.Chunk.SourcePath).Distinct().ToList();
        return new Answer(text, sources, Grounded: true);
    }

    private static Answer NotGrounded(string message) => new(message, [], Grounded: false);
}
