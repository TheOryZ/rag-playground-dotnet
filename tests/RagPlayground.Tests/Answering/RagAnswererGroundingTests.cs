using Microsoft.Extensions.AI;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Answering;

public class RagAnswererGroundingTests
{
    private static readonly RoutingDecision LocalRoute = new(ModelTarget.Local, "SIMPLE_LOCAL");
    private static readonly RoutingDecision HostedRoute = new(ModelTarget.Hosted, "UNSUPPORTED_HOSTED");

    private static RagAnswerer Answerer(ScriptedChatClient chat, string content = "Annual leave is 25 days.")
    {
        var store = new InMemoryChunkStore { SearchResults = { new RetrievedChunk(new Chunk("hr/leave.md", "hr", "Leave", 0, content, "h"), 0.9) } };
        return new RagAnswerer(new Retriever(store, new FakeEmbeddingGenerator()), chat);
    }

    [Fact]
    public async Task ASupportedAnswer_IsReturned_WithOneCall()
    {
        var chat = new ScriptedChatClient(("You get 25 days.", LocalRoute));

        var answer = await Answerer(chat).AskAsync("How many leave days?", default);

        Assert.Equal("You get 25 days.", answer.Text);
        Assert.True(answer.Grounded);
        Assert.Equal(1, chat.Calls);
    }

    [Fact]
    public async Task AnInventedValue_IsRetriedOnceOnHosted_AndTheHostedAnswerIsReturned()
    {
        var chat = new ScriptedChatClient(("You get 28 days.", LocalRoute), ("You get 25 days.", HostedRoute));

        var answer = await Answerer(chat).AskAsync("How many leave days?", default);

        Assert.Equal("You get 25 days.", answer.Text);
        Assert.Equal(HostedRoute, answer.Route);
        Assert.Equal(["hr/leave.md"], answer.Sources);
        Assert.Equal(2, chat.Calls);
        Assert.False(chat.Contexts[0]!.PreviousAnswerUnsupported);
        Assert.True(chat.Contexts[1]!.PreviousAnswerUnsupported);
    }

    [Fact]
    public async Task WhenTheHostedAnswerIsAlsoUnsupported_TheNotFoundMessageIsReturned_WithoutSources()
    {
        var chat = new ScriptedChatClient(("28 days.", LocalRoute), ("30 days.", HostedRoute));

        var answer = await Answerer(chat).AskAsync("How many leave days?", default);

        Assert.Equal(Messages.English.NotInDocuments, answer.Text);
        Assert.False(answer.Grounded);
        Assert.Empty(answer.Sources);
        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "UNSUPPORTED_REFUSED"), answer.Route);
        Assert.Equal(2, chat.Calls);
    }

    [Fact]
    public async Task AFirstAnswerFromHosted_ThatIsUnsupported_IsRefused_WithoutASecondCall()
    {
        var chat = new ScriptedChatClient(("28 days.", new RoutingDecision(ModelTarget.Hosted, "LANGUAGE_HOSTED")));

        var answer = await Answerer(chat).AskAsync("How many leave days?", default);

        Assert.Equal(Messages.English.NotInDocuments, answer.Text);
        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "UNSUPPORTED_REFUSED"), answer.Route);
        Assert.Equal(1, chat.Calls);
    }

    [Fact]
    public async Task ASensitiveQuestion_IsNeverRetried_AndIsRefused()
    {
        var chat = new ScriptedChatClient(("28 days.", new RoutingDecision(ModelTarget.Local, "SENSITIVE_LOCAL")));

        var answer = await Answerer(chat).AskAsync("How many leave days?", default);

        Assert.Equal(Messages.English.NotInDocuments, answer.Text);
        Assert.Equal(new RoutingDecision(ModelTarget.Local, "UNSUPPORTED_REFUSED"), answer.Route);
        Assert.Equal(1, chat.Calls);
    }

    [Fact]
    public async Task WhenTheRetryIsBlockedOrFails_TheAnswerIsRefused_NotThrown()
    {
        var chat = new ScriptedChatClient(("28 days.", LocalRoute)) { ThrowOnSecondCall = new RoutingBlockedException("UNSUPPORTED_BLOCKED", "no hosted") };

        var answer = await Answerer(chat).AskAsync("How many leave days?", default);

        Assert.Equal(Messages.English.NotInDocuments, answer.Text);
        Assert.Equal(new RoutingDecision(ModelTarget.Local, "UNSUPPORTED_REFUSED"), answer.Route);
    }

    [Fact]
    public async Task ACancelledRetry_StillThrows()
    {
        var chat = new ScriptedChatClient(("28 days.", LocalRoute)) { ThrowOnSecondCall = new OperationCanceledException() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Answerer(chat).AskAsync("How many leave days?", default));
    }

    [Fact]
    public async Task TheCheck_UsesOnlyTheChunksTheHostedModelSaw()
    {
        // The hosted model never saw hr/salary.md, so a value that only appears there is unsupported.
        var store = new InMemoryChunkStore
        {
            SearchResults =
            {
                new RetrievedChunk(new Chunk("customer/pricing.md", "customer", "H", 0, "Fuel surcharge 7.5%.", "h"), 0.9),
                new RetrievedChunk(new Chunk("hr/salary.md", "hr", "H", 0, "Band 4200 EUR.", "h"), 0.8)
            }
        };
        var chat = new ScriptedChatClient(("4200 EUR.", new RoutingDecision(ModelTarget.Hosted, "LANGUAGE_HOSTED", WithheldSources: ["hr/salary.md"])));
        var answerer = new RagAnswerer(new Retriever(store, new FakeEmbeddingGenerator()), chat);

        var answer = await answerer.AskAsync("Yakıt ek ücreti ne kadar?", default);

        Assert.False(answer.Grounded);
    }

    [Fact]
    public async Task WithoutARoute_AnUnsupportedAnswer_IsRefused_NotRetried()
    {
        var chat = new ScriptedChatClient(("28 days.", null));

        var answer = await Answerer(chat).AskAsync("How many leave days?", default);

        Assert.Equal(Messages.English.NotInDocuments, answer.Text);
        Assert.Equal(1, chat.Calls);
    }

    [Fact]
    public async Task ATurkishRefusal_UsesTheTurkishMessage()
    {
        var chat = new ScriptedChatClient(("28 gün.", LocalRoute), ("30 gün.", HostedRoute));

        var answer = await Answerer(chat).AskAsync("Yıllık izin kaç gün?", default);

        Assert.Equal(Messages.Turkish.NotInDocuments, answer.Text);
    }

    private sealed class ScriptedChatClient(params (string Text, RoutingDecision? Route)[] script) : IChatClient
    {
        public int Calls { get; private set; }
        public List<ChatRoutingContext?> Contexts { get; } = [];
        public Exception? ThrowOnSecondCall { get; set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Contexts.Add(ChatRoutingContext.From(options));
            if (Calls == 1 && ThrowOnSecondCall is not null) { Calls++; throw ThrowOnSecondCall; }
            var (text, route) = script[Math.Min(Calls, script.Length - 1)];
            Calls++;
            var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text));
            if (route is not null)
                response.AdditionalProperties = new AdditionalPropertiesDictionary { [ChatRoutingContext.DecisionKey] = route };
            return Task.FromResult(response);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
