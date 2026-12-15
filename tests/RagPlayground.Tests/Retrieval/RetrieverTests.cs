using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Retrieval;

public class RetrieverTests
{
    private readonly InMemoryChunkStore _store = new();
    private readonly FakeEmbeddingGenerator _embedder = new();

    private static RetrievedChunk Hit(string path, double score) =>
        new(new Chunk(path, "hr", "H", 0, "content of " + path, "h".PadRight(64, '0')), score);

    private Retriever Create(RetrievalOptions? options = null) => new(_store, _embedder, options);

    [Fact]
    public async Task Retrieve_FiltersBelowMinScore_AndKeepsOrder()
    {
        _store.SearchResults.AddRange([Hit("a.md", 0.9), Hit("b.md", 0.7), Hit("c.md", 0.5)]);

        var results = await Create(new RetrievalOptions(TopK: 4, MinScore: 0.6)).RetrieveAsync("question", default);

        Assert.Equal(new[] { "a.md", "b.md" }, results.Select(r => r.Chunk.SourcePath));
    }

    [Fact]
    public async Task Retrieve_ScoreExactlyAtMinScore_IsKept()
    {
        _store.SearchResults.Add(Hit("a.md", 0.6));

        var results = await Create(new RetrievalOptions(MinScore: 0.6)).RetrieveAsync("question", default);

        Assert.Single(results);
    }

    [Fact]
    public async Task Retrieve_AsksStoreForTopKAndReturnsAtMostTopK()
    {
        _store.SearchResults.AddRange(Enumerable.Range(0, 10).Select(i => Hit($"{i}.md", 0.9 - i * 0.01)));

        var results = await Create(new RetrievalOptions(TopK: 3, MinScore: 0)).RetrieveAsync("question", default);

        Assert.Equal(3, _store.LastTopK);
        Assert.Equal(3, results.Count);
    }

    [Fact]
    public async Task Retrieve_EmbedsTheQuestionWithTheSameGeneratorAndPassesTheVectorToTheStore()
    {
        _store.SearchResults.Add(Hit("a.md", 0.9));

        await Create().RetrieveAsync("How many leave days?", default);

        Assert.Equal("How many leave days?", Assert.Single(_embedder.EmbeddedTexts));
        Assert.Equal(768, _store.LastQuery!.Length);
        Assert.Equal("How many leave days?".Length, _store.LastQuery[0]);   // fake vector encodes the text length
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t")]
    public async Task Retrieve_BlankQuestion_ReturnsEmpty_WithoutEmbeddingOrSearching(string question)
    {
        _store.SearchResults.Add(Hit("a.md", 0.9));

        var results = await Create().RetrieveAsync(question, default);

        Assert.Empty(results);
        Assert.Equal(0, _embedder.Calls);
        Assert.Null(_store.LastTopK);
    }

    [Fact]
    public async Task Retrieve_NothingStored_ReturnsEmpty()
    {
        Assert.Empty(await Create().RetrieveAsync("question", default));
    }

    [Theory]
    [InlineData(0, 0.5)]
    [InlineData(-1, 0.5)]
    [InlineData(4, -0.1)]
    [InlineData(4, 1.1)]
    public void RetrievalOptions_InvalidValues_Throw(int topK, double minScore)
    {
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => new RetrievalOptions(topK, minScore));
    }
}
