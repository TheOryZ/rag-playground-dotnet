using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Answering;

public class RagAnswererPageCitationTests
{
    private static RetrievedChunk Hit(string path, double score, int? page, string content = "Fee is 12 EUR.") =>
        new(new Chunk(path, "docs", "H", 0, content, "h", Page: page), score);

    private static async Task<Answer> Ask(string question, params RetrievedChunk[] hits)
    {
        var store = new InMemoryChunkStore();
        store.SearchResults.AddRange(hits);
        return await new RagAnswerer(new Retriever(store, new FakeEmbeddingGenerator()), new FakeChatClient("12 EUR")).AskAsync(question, default);
    }

    [Fact]
    public async Task ASourceWithAPage_ShowsThePage() =>
        Assert.Equal(["docs/a.pdf (p. 3)"], (await Ask("What is the fee?", Hit("docs/a.pdf", 0.9, 3))).Sources);

    [Fact]
    public async Task SeveralPagesOfOneDocument_AreListedOnceInOrder() =>
        Assert.Equal(["docs/a.pdf (p. 3, 5)"], (await Ask("What is the fee?", Hit("docs/a.pdf", 0.9, 5), Hit("docs/a.pdf", 0.85, 3), Hit("docs/a.pdf", 0.8, 5))).Sources);

    [Fact]
    public async Task AChunkOutsideTheScoreWindow_DoesNotAddItsPage() =>
        Assert.Equal(["docs/a.pdf (p. 3)"], (await Ask("What is the fee?", Hit("docs/a.pdf", 0.9, 3), Hit("docs/a.pdf", 0.6, 9))).Sources);

    [Fact]
    public async Task ADocumentWithoutPages_ShowsOnlyThePath() =>
        Assert.Equal(["docs/a.md"], (await Ask("What is the fee?", Hit("docs/a.md", 0.9, null))).Sources);

    [Fact]
    public async Task ATurkishQuestion_UsesTheTurkishPageLabel() =>
        Assert.Equal(["docs/a.pdf (s. 3)"], (await Ask("Ücret nedir?", Hit("docs/a.pdf", 0.9, 3))).Sources);
}
