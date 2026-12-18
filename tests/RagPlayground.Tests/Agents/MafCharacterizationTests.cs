using System.ComponentModel;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace RagPlayground.Tests.Agents;

/// <summary>
/// Microsoft Agent Framework 1.29 ile ilgili varsayımlarımızı sabitler (plan T0): AsAIAgent araç döngüsünü kendisi çalıştırır mı,
/// araç çağrıları koşu sonucundan okunabilir mi. Gerçek model yok; komut dizili sahte IChatClient kullanılır.
/// </summary>
public class MafCharacterizationTests
{
    private int _echoCalls;

    [Description("Echoes the text back.")]
    private string Echo([Description("Text to echo")] string text) { _echoCalls++; return $"echo:{text}"; }

    /// <summary>İlk çağrıda bir araç çağırır, araç sonucunu görünce "done" der.</summary>
    private sealed class ScriptedChatClient : IChatClient
    {
        public int Calls;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            var sawResult = messages.Any(m => m.Contents.OfType<FunctionResultContent>().Any());
            return Task.FromResult(sawResult
                ? new ChatResponse(new ChatMessage(ChatRole.Assistant, "done"))
                : new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    [new FunctionCallContent("call-1", "Echo", new Dictionary<string, object?> { ["text"] = "hi" })])));
        }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task AsAIAgent_RunsTheToolLoopItself_AndReturnsTheFinalAnswer()
    {
        var client = new ScriptedChatClient();
        var agent = client.AsAIAgent(instructions: "Use the tools.", tools: [AIFunctionFactory.Create(Echo)]);

        var response = await agent.RunAsync("say hi");

        Assert.Equal(1, _echoCalls);          // the framework invoked the function
        Assert.Equal(2, client.Calls);        // call 1: tool call, call 2: final answer
        Assert.Equal("done", response.Text);
    }

    [Fact]
    public async Task TheToolCallsAndResults_CanBeReadFromTheRunResponse()
    {
        var agent = new ScriptedChatClient().AsAIAgent(instructions: "x", tools: [AIFunctionFactory.Create(Echo)]);

        var response = await agent.RunAsync("say hi");

        var calls = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
        var results = response.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToList();
        Assert.Equal("Echo", Assert.Single(calls).Name);
        Assert.Equal("echo:hi", Assert.Single(results).Result?.ToString());
    }
}
