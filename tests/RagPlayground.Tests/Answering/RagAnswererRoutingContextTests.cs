using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Answering;

public class RagAnswererRoutingContextTests
{
    [Fact]
    public async Task Ask_PassesTheQuestionAndChunksToTheChatClient_AsRoutingContext()
    {
        var store = new InMemoryChunkStore
        {
            SearchResults = { new RetrievedChunk(new Chunk("hr/leave.md", "hr", "Leave", 0, "24 days", "h"), 0.9) }
        };
        var chat = new FakeChatClient("24 days");
        var answerer = new RagAnswerer(new Retriever(store, new FakeEmbeddingGenerator()), chat);

        await answerer.AskAsync("How many leave days?", default);

        var context = ChatRoutingContext.From(chat.LastOptions);
        Assert.NotNull(context);
        Assert.Equal("How many leave days?", context!.Question);
        Assert.Equal("hr/leave.md", Assert.Single(context.Chunks).Chunk.SourcePath);
        Assert.False(context.IsBatch);
        Assert.Equal(0f, chat.LastOptions!.Temperature);
    }

    [Fact]
    public async Task Ask_ReportsTheRoutingDecision_WhenTheChatClientAnnotatesTheResponse()
    {
        var store = new InMemoryChunkStore { SearchResults = { new RetrievedChunk(new Chunk("a.md", "x", "H", 0, "text", "h"), 0.9) } };
        var chat = new FakeChatClient("answer") { Decision = new RoutingDecision(ModelTarget.Hosted, "LANGUAGE_HOSTED") };
        var answerer = new RagAnswerer(new Retriever(store, new FakeEmbeddingGenerator()), chat);

        var answer = await answerer.AskAsync("Yakıt ek ücreti yüzde kaç?", default);

        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "LANGUAGE_HOSTED"), answer.Route);
    }

    [Fact]
    public async Task Ask_RouteIsNull_WhenNoModelWasCalled()
    {
        var answerer = new RagAnswerer(new Retriever(new InMemoryChunkStore(), new FakeEmbeddingGenerator()), new FakeChatClient());

        var answer = await answerer.AskAsync("What is the capital of France?", default);

        Assert.Null(answer.Route);
    }

    [Fact]
    public async Task Ask_Sources_LeaveOutDocumentsWithheldFromTheHostedModel()
    {
        var store = new InMemoryChunkStore
        {
            SearchResults =
            {
                new RetrievedChunk(new Chunk("customer/pricing.md", "customer", "H", 0, "7.5%", "h"), 0.8),
                new RetrievedChunk(new Chunk("hr/expenses.md", "hr", "H", 0, "secret", "h"), 0.7),
            }
        };
        var chat = new FakeChatClient("7.5%") { Decision = new RoutingDecision(ModelTarget.Hosted, "LANGUAGE_HOSTED", WithheldSources: ["hr/expenses.md"]) };
        var answerer = new RagAnswerer(new Retriever(store, new FakeEmbeddingGenerator()), chat);

        var answer = await answerer.AskAsync("Yakıt ek ücreti yüzde kaç?", default);

        Assert.Equal(["customer/pricing.md"], answer.Sources);
    }
}
