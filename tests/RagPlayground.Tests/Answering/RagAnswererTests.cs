using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Answering;

public class RagAnswererTests
{
    private readonly InMemoryChunkStore _store = new();
    private readonly FakeEmbeddingGenerator _embedder = new();
    private readonly FakeChatClient _chat = new();
    private readonly RagAnswerer _answerer;

    public RagAnswererTests() =>
        _answerer = new RagAnswerer(new Retriever(_store, _embedder), _chat);

    private void Found(params (string Path, double Score)[] hits) =>
        _store.SearchResults.AddRange(hits.Select(h => new RetrievedChunk(
            new Chunk(h.Path, "hr", "H", 0, "content", "h".PadRight(64, '0')), h.Score)));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Ask_BlankQuestion_ReturnsNotGrounded_WithoutCallingAnyModel(string question)
    {
        var answer = await _answerer.AskAsync(question, default);

        Assert.Equal(RagAnswerer.EmptyQuestionMessage, answer.Text);
        Assert.False(answer.Grounded);
        Assert.Empty(answer.Sources);
        Assert.Equal(0, _chat.Calls);
        Assert.Equal(0, _embedder.Calls);
    }

    [Fact]
    public async Task Ask_NoRelevantChunks_ReturnsFixedMessage_WithoutCallingTheChatModel()
    {
        Found(("a.md", 0.30));   // below the default MinScore

        var answer = await _answerer.AskAsync("What is the capital of France?", default);

        Assert.Equal(RagAnswerer.NotInDocumentsMessage, answer.Text);
        Assert.False(answer.Grounded);
        Assert.Empty(answer.Sources);
        Assert.Equal(0, _chat.Calls);
    }

    [Fact]
    public async Task Ask_ReturnsModelTextAndDistinctSourcesInRetrievalOrder()
    {
        Found(("b.md", 0.9), ("a.md", 0.8), ("b.md", 0.7));
        _chat.Reply = "  24 working days.  ";

        var answer = await _answerer.AskAsync("How many days?", default);

        Assert.Equal("24 working days.", answer.Text);
        Assert.True(answer.Grounded);
        Assert.Equal(new[] { "b.md", "a.md" }, answer.Sources);
    }

    [Theory]
    [InlineData("NOT_IN_DOCUMENTS")]
    [InlineData("  not_in_documents.  ")]
    [InlineData("NOT_IN_DOCUMENTS\n")]
    public async Task Ask_ModelSaysNotInDocuments_ReturnsFixedMessage_WithoutSources(string reply)
    {
        Found(("a.md", 0.9));
        _chat.Reply = reply;

        var answer = await _answerer.AskAsync("Something unrelated?", default);

        Assert.Equal(RagAnswerer.NotInDocumentsMessage, answer.Text);
        Assert.False(answer.Grounded);
        Assert.Empty(answer.Sources);
    }

    [Fact]
    public async Task Ask_EmptyModelResponse_ReturnsNotGrounded()
    {
        Found(("a.md", 0.9));
        _chat.Reply = "   ";

        var answer = await _answerer.AskAsync("Question?", default);

        Assert.Equal(RagAnswerer.EmptyAnswerMessage, answer.Text);
        Assert.False(answer.Grounded);
    }

    [Fact]
    public async Task Ask_SendsGroundedPromptWithTemperatureZero()
    {
        Found(("a.md", 0.9));

        await _answerer.AskAsync("How many days?", default);

        Assert.Equal(0f, _chat.LastOptions!.Temperature);
        Assert.Contains("<document source=\"a.md\"", _chat.LastMessages[1].Text);
        Assert.Contains("How many days?", _chat.LastMessages[1].Text);
    }
}
