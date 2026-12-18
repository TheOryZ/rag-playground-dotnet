using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using RagPlayground.Cli;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Core.Sales;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Cli;

public sealed class CliAppTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rag-cli-" + Guid.NewGuid().ToString("N"));
    private readonly InMemoryChunkStore _store = new();
    private readonly FakeEmbeddingGenerator _embedder = new();
    private readonly FakeChatClient _chat = new("24 working days.");
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();
    private readonly ServiceProvider _services;
    private IQuestionAgent? _agent;                       // set by a test before the first ask; null = agent not configured
    private readonly FakeSeeder _seeder = new();

    public CliAppTests()
    {
        Directory.CreateDirectory(_root);
        var services = new ServiceCollection();
        services.AddSingleton<IChunkStore>(_store);
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(_embedder);
        services.AddSingleton<IChatClient>(_chat);
        services.AddSingleton(sp => new IngestionService(_store, _embedder, extractors: [new FailingExtractor()]));
        services.AddSingleton(sp => new RagAnswerer(new Retriever(_store, _embedder), _chat));
        services.AddSingleton(sp => new QuestionService(new Retriever(_store, _embedder), new ModelRouter(new RoutingOptions([], [])),
            sp.GetRequiredService<RagAnswerer>(), _agent, () => true));
        services.AddSingleton<ISalesSeeder>(_seeder);
        _services = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Task<int> Run(string[] args, string input = "") =>
        CliApp.RunAsync(args, new StringReader(input), _out, _err, _services, default);

    private void StoreHit(string path, double score) =>
        _store.SearchResults.Add(new RetrievedChunk(new Chunk(path, "hr", "H", 0, "content: 24 working days, 7,5 percent", "h".PadRight(64, '0')), score));

    [Fact]
    public async Task NoArguments_PrintsUsage_AndReturns2()
    {
        var code = await Run([]);

        Assert.Equal(2, code);
        Assert.Contains("ingest", _err.ToString());
        Assert.Contains("ask", _err.ToString());
    }

    [Fact]
    public async Task UnknownCommand_PrintsUsage_AndReturns2()
    {
        var code = await Run(["frobnicate"]);

        Assert.Equal(2, code);
        Assert.Contains("frobnicate", _err.ToString());
    }

    [Fact]
    public async Task Ingest_PrintsCounts_AndStoresChunks()
    {
        File.WriteAllText(Path.Combine(_root, "a.md"), "# A\n\none\n\n# B\n\ntwo");

        var code = await Run(["ingest", _root]);

        Assert.Equal(0, code);
        Assert.Contains("1 documents, 2 chunks (0 unchanged)", _out.ToString());
        Assert.Equal(2, _store.Chunks.Count);
    }

    [Fact]
    public async Task Ingest_SecondRun_ReportsUnchangedChunks()
    {
        File.WriteAllText(Path.Combine(_root, "a.md"), "# A\n\none");
        await Run(["ingest", _root]);
        _out.GetStringBuilder().Clear();

        await Run(["ingest", _root]);

        Assert.Contains("1 documents, 1 chunks (1 unchanged)", _out.ToString());
    }

    private sealed class FailingExtractor : IDocumentExtractor
    {
        public string Extension => ".bad";
        public string Extract(string path) => throw new IOException("the PDF has no readable text layer");
    }

    private void UnreadableAndReadable()
    {
        File.WriteAllText(Path.Combine(_root, "a.md"), "# A\n\none");
        File.WriteAllText(Path.Combine(_root, "scan.bad"), "x");
    }

    [Fact]
    public async Task Ingest_AnUnreadableFile_StopsTheIngest_ByDefault()
    {
        UnreadableAndReadable();

        var code = await Run(["ingest", _root]);

        Assert.Equal(1, code);
        Assert.Contains("scan.bad", _err.ToString());
        Assert.Empty(_store.Chunks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ingest_SkipUnreadable_IngestsTheRest_AndListsTheSkippedFiles(bool flagFirst)
    {
        UnreadableAndReadable();

        var code = await Run(flagFirst ? ["ingest", "--skip-unreadable", _root] : ["ingest", _root, "--skip-unreadable"]);

        Assert.Equal(0, code);
        var output = _out.ToString();
        Assert.Contains("1 documents, 1 chunks", output);
        Assert.Contains("Skipped 1 unreadable file", output);
        Assert.Contains("scan.bad", output);
        Assert.Contains("no readable text layer", output);
    }

    [Fact]
    public async Task Ingest_AnUnknownOption_PrintsUsage_AndReturns2()
    {
        var code = await Run(["ingest", _root, "--frobnicate"]);

        Assert.Equal(2, code);
        Assert.Contains("--frobnicate", _err.ToString());
        Assert.Contains("--skip-unreadable", _err.ToString());
    }

    [Fact]
    public async Task Ingest_MissingFolder_PrintsOneLineError_NotAStackTrace()
    {
        var code = await Run(["ingest", Path.Combine(_root, "nope")]);

        Assert.Equal(1, code);
        var error = _err.ToString();
        Assert.Contains("not found", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at ", error);
        Assert.Single(error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task Ask_PrintsAnswerAndSources()
    {
        StoreHit("hr/leave.md", 0.9);

        var code = await Run(["ask", "How", "many", "days?"]);

        Assert.Equal(0, code);
        var output = _out.ToString();
        Assert.Contains("24 working days.", output);
        Assert.Contains("Sources:", output);
        Assert.Contains("hr/leave.md", output);
    }

    [Fact]
    public async Task Ask_WordsAreJoinedIntoOneQuestion()
    {
        StoreHit("hr/leave.md", 0.9);

        await Run(["ask", "How", "many", "days?"]);

        Assert.Equal("How many days?", _embedder.EmbeddedTexts.Single());
    }

    [Fact]
    public async Task Ask_NothingRelevant_PrintsFixedMessage_WithoutSourcesSection()
    {
        var code = await Run(["ask", "capital of France?"]);

        Assert.Equal(0, code);
        Assert.Contains(RagAnswerer.NotInDocumentsMessage, _out.ToString());
        Assert.DoesNotContain("Sources:", _out.ToString());
    }

    [Fact]
    public async Task Ask_WithoutQuestion_ReadsQuestionsFromInput_UntilAnEmptyLine()
    {
        StoreHit("hr/leave.md", 0.9);

        var code = await Run(["ask"], input: "first question\nsecond question\n\nignored\n");

        Assert.Equal(0, code);
        Assert.Equal(new[] { "first question", "second question" }, _embedder.EmbeddedTexts);
    }

    [Fact]
    public async Task Ask_TurkishQuestion_PrintsTurkishLabelAndMessage()
    {
        StoreHit("hr/leave.md", 0.9);

        await Run(["ask", "Yıllık", "izin", "kaç", "gün?"]);

        var output = _out.ToString();
        Assert.Contains("Kaynaklar:", output);
        Assert.DoesNotContain("Sources:", output);
    }

    [Fact]
    public async Task Ask_TurkishQuestion_NothingRelevant_PrintsTurkishMessage()
    {
        await Run(["ask", "Fransa'nın", "başkenti", "neresidir?"]);

        Assert.Contains(RagPlayground.Core.Answering.Messages.Turkish.NotInDocuments, _out.ToString());
        Assert.DoesNotContain("Kaynaklar:", _out.ToString());
    }

    [Fact]
    public async Task Ask_PrintsTheRoutingLine_WhenAModelWasUsed()
    {
        StoreHit("hr/leave.md", 0.9);
        _chat.Decision = new RagPlayground.Core.Routing.RoutingDecision(RagPlayground.Core.Routing.ModelTarget.Hosted, "LANGUAGE_HOSTED");

        await Run(["ask", "How", "many", "days?"]);

        Assert.Contains("[hosted: LANGUAGE_HOSTED]", _out.ToString());
    }

    [Fact]
    public async Task Ask_PrintsNoRoutingLine_WhenNoModelWasCalled()
    {
        await Run(["ask", "What", "is", "this?"]);

        Assert.DoesNotContain("[local", _out.ToString());
        Assert.DoesNotContain("[hosted", _out.ToString());
    }

    [Fact]
    public async Task Ask_MentionsWithheldConfidentialDocuments_InTheRoutingLine()
    {
        StoreHit("customer/pricing.md", 0.9);
        _chat.Decision = new RagPlayground.Core.Routing.RoutingDecision(RagPlayground.Core.Routing.ModelTarget.Hosted, "LANGUAGE_HOSTED", WithheldSources: ["hr/expenses.md"]);

        await Run(["ask", "Yakıt", "ek", "ücreti?"]);

        Assert.Contains("[hosted: LANGUAGE_HOSTED, 1 confidential document withheld]", _out.ToString());
    }

    private sealed class FakeSeeder : ISalesSeeder
    {
        public int Calls;
        public Task<(int Orders, int Customers)> SeedAsync(CancellationToken ct) { Calls++; return Task.FromResult((1200, 25)); }
    }

    private sealed class FakeAgent(Answer? answer) : IQuestionAgent
    {
        public Task<Answer?> TryAnswerAsync(string question, CancellationToken ct) => Task.FromResult(answer);
    }

    [Fact]
    public async Task Ask_WithAnAgentAnswer_PrintsToolLinesBeforeTheSources_AndTheAgentRoute()
    {
        _agent = new FakeAgent(new Answer("Total was 142,310.50 EUR.", ["sales database (GetSalesTotal)"], true, "en",
            new RoutingDecision(ModelTarget.Hosted, "AGENT_HOSTED"),
            ["[tool] GetSalesTotal(from=2026-03-01, to=2026-03-31) -> Total sales ... 142,310.50 EUR in 38 orders."]));

        var code = await Run(["ask", "What", "were", "the", "sales", "in", "March", "2026?"]);

        var text = _out.ToString();
        Assert.Equal(0, code);
        Assert.Contains("Total was 142,310.50 EUR.", text);
        Assert.True(text.IndexOf("[tool] GetSalesTotal", StringComparison.Ordinal) < text.IndexOf("Sources:", StringComparison.Ordinal));
        Assert.Contains("  - sales database (GetSalesTotal)", text);
        Assert.Contains("[hosted: AGENT_HOSTED]", text);
    }

    [Fact]
    public async Task Ask_WithoutAnAgent_PrintsNoToolLines()
    {
        StoreHit("hr/leave.md", 0.9);

        await Run(["ask", "How", "many", "leave", "days?"]);

        Assert.DoesNotContain("[tool]", _out.ToString());
    }

    [Fact]
    public async Task SeedSales_PrintsTheCounts()
    {
        var code = await Run(["seed-sales"]);

        Assert.Equal(0, code);
        Assert.Contains("Seeded 1200 orders, 25 customers.", _out.ToString());
        Assert.Equal(1, _seeder.Calls);
    }

    [Fact]
    public async Task SeedSales_WithExtraArguments_PrintsUsage_AndReturns2()
    {
        var code = await Run(["seed-sales", "--drop"]);

        Assert.Equal(2, code);
        Assert.Equal(0, _seeder.Calls);
        Assert.Contains("seed-sales", _err.ToString());
    }

    [Fact]
    public async Task Usage_MentionsSeedSales()
    {
        await Run([]);

        Assert.Contains("seed-sales", _err.ToString());
    }
}
