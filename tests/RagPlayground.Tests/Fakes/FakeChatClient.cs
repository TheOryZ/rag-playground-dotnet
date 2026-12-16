using Microsoft.Extensions.AI;

namespace RagPlayground.Tests.Fakes;

/// <summary>Sabit bir yanıt döndüren ve kendisine sorulanı kaydeden sohbet istemcisi.</summary>
public sealed class FakeChatClient(string reply = "fake answer") : IChatClient
{
    public int Calls { get; private set; }
    public List<ChatMessage> LastMessages { get; private set; } = [];
    public ChatOptions? LastOptions { get; private set; }
    public string Reply { get; set; } = reply;
    /// <summary>Ayarlanırsa yanıta yönlendirme kararı olarak eklenir (yönlendiren istemciyi taklit eder).</summary>
    public RagPlayground.Core.Routing.RoutingDecision? Decision { get; set; }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastMessages = messages.ToList();
        LastOptions = options;
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, Reply));
        if (Decision is not null)
            response.AdditionalProperties = new AdditionalPropertiesDictionary { [RagPlayground.Core.Routing.ChatRoutingContext.DecisionKey] = Decision };
        return Task.FromResult(response);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose() { }
}
