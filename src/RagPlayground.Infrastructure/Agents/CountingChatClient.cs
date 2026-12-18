using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace RagPlayground.Infrastructure.Agents;

/// <summary>Her model isteğini <paramref name="onCall"/> ile bildirir (bulut kotası sayacı). Araç döngüsünün her turu ayrı bir istektir.</summary>
public sealed class CountingChatClient(IChatClient inner, Action onCall) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        onCall();
        return base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        onCall();
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken)) yield return update;
    }
}
