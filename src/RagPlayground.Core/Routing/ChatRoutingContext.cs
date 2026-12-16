using Microsoft.Extensions.AI;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Routing;

/// <summary>
/// Sohbet istemcisi yalnızca mesajları görür; getirilen parçaları göremez. <see cref="RagAnswerer"/> bu bağlamı
/// <see cref="ChatOptions.AdditionalProperties"/> ile iletir, yönlendiren istemci okur.
/// </summary>
public sealed record ChatRoutingContext(string Question, IReadOnlyList<RetrievedChunk> Chunks, bool IsBatch = false, bool PreviousAnswerUnsupported = false)
{
    public const string Key = "rag.routing.context";
    public const string DecisionKey = "rag.routing.decision";

    public ChatOptions ApplyTo(ChatOptions options)
    {
        options.AdditionalProperties ??= new AdditionalPropertiesDictionary();
        options.AdditionalProperties[Key] = this;
        return options;
    }

    public static ChatRoutingContext? From(ChatOptions? options) =>
        options?.AdditionalProperties is { } p && p.TryGetValue(Key, out var v) ? v as ChatRoutingContext : null;
}
