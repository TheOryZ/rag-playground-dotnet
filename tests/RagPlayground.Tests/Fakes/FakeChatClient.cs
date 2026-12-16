using Microsoft.Extensions.AI;

namespace RagPlayground.Tests.Fakes;

/// <summary>Sabit bir yanıt döndüren ve kendisine sorulanı kaydeden sohbet istemcisi.</summary>
public sealed class FakeChatClient(string reply = "fake answer") : IChatClient
{
    public int Calls { get; private set; }
    public List<ChatMessage> LastMessages { get; private set; } = [];
    public ChatOptions? LastOptions { get; private set; }
    public string Reply { get; set; } = reply;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastMessages = messages.ToList();
        LastOptions = options;
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply)));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
