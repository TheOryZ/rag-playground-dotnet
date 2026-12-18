using Microsoft.Extensions.AI;

namespace RagPlayground.Tests.Fakes;

/// <summary>Her model çağrısında <paramref name="step"/> (çağrı numarası, o ana kadarki mesajlar) ile cevap üretir: araç çağrısı veya metin.</summary>
public sealed class ScriptedChatClient(Func<int, IList<ChatMessage>, CancellationToken, Task<ChatResponse>> step) : IChatClient
{
    public int Calls { get; private set; }
    public List<IList<ChatMessage>> Seen { get; } = [];
    public ChatOptions? LastOptions { get; private set; }

    public ScriptedChatClient(Func<int, IList<ChatMessage>, ChatResponse> step)
        : this((n, m, _) => Task.FromResult(step(n, m))) { }

    public static ChatResponse Say(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    public static ChatResponse CallTool(string name, params (string Key, object? Value)[] args) =>
        new(new ChatMessage(ChatRole.Assistant,
            [new FunctionCallContent(Guid.NewGuid().ToString("N"), name, args.ToDictionary(a => a.Key, a => a.Value))]));

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Seen.Add(list);
        LastOptions = options;
        return step(Calls++, list, cancellationToken);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
