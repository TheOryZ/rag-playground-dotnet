using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Agents;

public class QuestionServiceTests
{
    private sealed class FakeAgent(Answer? result) : IQuestionAgent
    {
        public int Calls;
        public Task<Answer?> TryAnswerAsync(string question, CancellationToken ct) { Calls++; return Task.FromResult(result); }
    }

    private static readonly Answer AgentAnswer = new("agent says 42 EUR", ["sales database (GetSalesTotal)"], true, "en",
        new RoutingDecision(ModelTarget.Hosted, "AGENT_HOSTED"));

    private static RetrievedChunk Hit(string source, double score, bool confidential = false) =>
        new(new Chunk(source, "cat", "H", 0, "Some policy text without numbers.", "h", confidential), score);

    private sealed record Setup(QuestionService Service, FixedResultsStore Store, FakeChatClient LocalChat, FakeAgent? Agent);

    private static Setup Create(RetrievedChunk[] chunks, FakeAgent? agent, bool hostedAvailable = true)
    {
        var store = new FixedResultsStore(chunks);
        var retriever = new Retriever(store, new FakeEmbeddingGenerator());
        var chat = new FakeChatClient("local answer");
        var router = new ModelRouter(new RoutingOptions([], []));
        var service = new QuestionService(retriever, router, new RagAnswerer(retriever, chat), agent, () => hostedAvailable);
        return new Setup(service, store, chat, agent);
    }

    [Fact]
    public async Task AConfidentialTopChunk_StaysOnTheLocalPath_AndNeverReachesTheAgent()
    {
        var s = Create([Hit("hr/salary.md", 0.9, confidential: true)], new FakeAgent(AgentAnswer));

        var answer = await s.Service.AskAsync("What is the salary band?", default);

        Assert.Equal(0, s.Agent!.Calls);
        Assert.Equal(1, s.LocalChat.Calls);
        Assert.Equal("local answer", answer.Text);
    }

    [Fact]
    public async Task ASimpleLocalDecision_StaysLocal()
    {
        var s = Create([Hit("a.md", 0.8)], new FakeAgent(AgentAnswer));

        var answer = await s.Service.AskAsync("What is the policy?", default);

        Assert.Equal(0, s.Agent!.Calls);
        Assert.Equal("local answer", answer.Text);
    }

    [Fact]
    public async Task AHostedDecision_RunsTheAgent_AndSkipsTheLocalModel()
    {
        var s = Create([Hit("a.md", 0.8)], new FakeAgent(AgentAnswer));

        var answer = await s.Service.AskAsync("Politika nedir?", default);           // Turkish -> LANGUAGE_HOSTED

        Assert.Equal(1, s.Agent!.Calls);
        Assert.Equal(0, s.LocalChat.Calls);
        Assert.Equal("AGENT_HOSTED", answer.Route!.ReasonCode);
        Assert.Equal("agent says 42 EUR", answer.Text);
    }

    [Fact]
    public async Task ATrailingConfidentialChunk_DoesNotKeepAHostedQuestionOffTheAgent()
    {
        var s = Create([Hit("a.md", 0.9), Hit("hr/salary.md", 0.5, confidential: true)], new FakeAgent(AgentAnswer));

        await s.Service.AskAsync("Politika nedir?", default);

        Assert.Equal(1, s.Agent!.Calls);   // the agent's search tool filters the confidential chunk itself
    }

    [Fact]
    public async Task NoChunksAtAll_GoesToTheAgent_WhenHostedIsAvailable()
    {
        var s = Create([], new FakeAgent(AgentAnswer));

        var answer = await s.Service.AskAsync("What were the sales in March 2026?", default);

        Assert.Equal(1, s.Agent!.Calls);
        Assert.Equal("agent says 42 EUR", answer.Text);
        Assert.Equal(0, s.LocalChat.Calls);
    }

    [Fact]
    public async Task NoChunksAtAll_AndNoHosted_GivesTheNotFoundMessage_WithoutTheAgent()
    {
        var s = Create([], new FakeAgent(AgentAnswer), hostedAvailable: false);

        var answer = await s.Service.AskAsync("What were the sales in March 2026?", default);

        Assert.Equal(0, s.Agent!.Calls);
        Assert.Equal(Messages.English.NotInDocuments, answer.Text);
        Assert.False(answer.Grounded);
    }

    [Fact]
    public async Task AHostedDecision_WithoutAvailableHosted_DoesNotUseTheAgent()
    {
        var s = Create([Hit("a.md", 0.8)], new FakeAgent(AgentAnswer), hostedAvailable: false);

        var answer = await s.Service.AskAsync("Politika nedir?", default);

        Assert.Equal(0, s.Agent!.Calls);
        Assert.Equal("local answer", answer.Text);
    }

    [Fact]
    public async Task WhenTheAgentCannotRun_TheDocumentPathAnswers_WithoutRetrievingAgain()
    {
        var s = Create([Hit("a.md", 0.8)], new FakeAgent(null));

        var answer = await s.Service.AskAsync("Politika nedir?", default);

        Assert.Equal(1, s.Agent!.Calls);
        Assert.Equal("local answer", answer.Text);
        Assert.Equal(1, s.Store.SearchCalls);        // chunks are reused, not fetched twice
    }

    [Fact]
    public async Task WithoutAnAgent_TheBehaviourIsTheDocumentPathAsBefore()
    {
        var s = Create([Hit("a.md", 0.8)], agent: null);

        var answer = await s.Service.AskAsync("Politika nedir?", default);

        Assert.Equal("local answer", answer.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ABlankQuestion_GetsTheExistingMessage_WithoutRetrievalOrAgent(string question)
    {
        var s = Create([Hit("a.md", 0.8)], new FakeAgent(AgentAnswer));

        var answer = await s.Service.AskAsync(question, default);

        Assert.Equal(Messages.English.EmptyQuestion, answer.Text);
        Assert.Equal(0, s.Store.SearchCalls);
        Assert.Equal(0, s.Agent!.Calls);
    }
}
