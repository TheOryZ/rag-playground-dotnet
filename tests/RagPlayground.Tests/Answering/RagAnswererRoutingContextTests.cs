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
}
