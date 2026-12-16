using Microsoft.Data.SqlClient;
using Microsoft.Extensions.AI;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Gerçek Ollama + gerçek SQL Server 2025 + sentetik veri seti. Bir kez, geçici bir veritabanına (RagPlayground_E2E)
/// yükler ve geri getirmeyi gerçek sorularla ölçer.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RetrievalEndToEndFixture : IAsyncLifetime
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("RAG_E2E_SQL")
        ?? @"Server=localhost\SQL2025;Database=RagPlayground_E2E;Integrated Security=True;TrustServerCertificate=True";

    public static readonly OllamaOptions Ollama = new("http://127.0.0.1:11434", "llama3.2:3b", "bge-m3", 1024);

    public SqlServerChunkStore Store { get; } = new(ConnectionString, Ollama.EmbeddingDimensions);
    public IEmbeddingGenerator<string, Embedding<float>> Embedder { get; } = OllamaClients.CreateEmbeddingGenerator(Ollama);
    public IngestionResult Ingested { get; private set; } = new(0, 0, 0);

    public async Task InitializeAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        await OllamaPreflight.CheckAsync(Ollama, http, default);
        await SqlServerChunkStore.EnsureDatabaseAsync(ConnectionString, default);
        await Store.EnsureSchemaAsync(default);
        Ingested = await new IngestionService(Store, Embedder, extractors: [new RagPlayground.Infrastructure.Documents.DocxExtractor(), new RagPlayground.Infrastructure.Documents.PdfExtractor()])
            .IngestAsync(FindDatasetRoot(), default);
    }

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        var builder = new SqlConnectionStringBuilder(ConnectionString);
        var name = builder.InitialCatalog;
        builder.InitialCatalog = "master";
        await using var conn = new SqlConnection(builder.ConnectionString);
        await conn.OpenAsync();
        var cmd = new SqlCommand(
            """
            IF DB_ID(@n) IS NOT NULL
            BEGIN
                DECLARE @sql nvarchar(800) = N'ALTER DATABASE ' + QUOTENAME(@n) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@n);
                EXEC (@sql);
            END
            """, conn);
        cmd.Parameters.AddWithValue("@n", name);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string FindDatasetRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "kestrel-haul")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "data", "kestrel-haul");
    }
}

[CollectionDefinition("E2E")]
public sealed class EndToEndCollection : ICollectionFixture<RetrievalEndToEndFixture>;

[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class RetrievalEndToEndTests(RetrievalEndToEndFixture fixture, ITestOutputHelper output)
{
    public static TheoryData<string, string> AnswerableQuestions => new()
    {
        { "How many annual leave days do I get after 5 years of service?", "hr/annual-leave-policy.md" },
        { "What is the fuel surcharge?", "customer/pricing-and-surcharges.md" },
        { "How early must customs documents arrive before the truck reaches the border?", "compliance/customs-clearance-guide.md" },
        { "What is the maximum parcel weight?", "customer/customer-support-faq.md" },
        { "What is the recovery time objective for the TMS?", "operations/business-continuity-plan.md" },
        { "How much liability insurance must a subcontractor carry?", "compliance/subcontractor-carrier-handbook.md" },
        { "How long does a driver have to rest each day?", "hr/driver-working-hours.md" },
        { "What is the forklift speed limit indoors?", "safety/warehouse-safety-rules.md" },
    };

    private Retriever NoThreshold => new(fixture.Store, fixture.Embedder, new RetrievalOptions(TopK: 5, MinScore: 0));

    [Fact]
    public void Dataset_WasIngested()
    {
        output.WriteLine($"ingested: {fixture.Ingested}");
        Assert.Equal(26, fixture.Ingested.Documents);   // 22 internal markdown + 2 confidential markdown (HR) + 1 Word + 1 PDF
        Assert.True(fixture.Ingested.Chunks >= 60);
    }

    [Theory]
    [MemberData(nameof(AnswerableQuestions))]
    public async Task Question_FindsTheRightDocumentInTop3(string question, string expectedSource)
    {
        var results = await NoThreshold.RetrieveAsync(question, default);

        output.WriteLine($"Q: {question}");
        foreach (var r in results)
            output.WriteLine($"   {r.Score:F3}  {r.Chunk.SourcePath}  [{r.Chunk.Heading}]");

        Assert.Contains(results.Take(3), r => r.Chunk.SourcePath == expectedSource);
    }

    [Theory]
    [InlineData("What is the capital of France?")]
    [InlineData("Who won the football world cup in 2018?")]
    [InlineData("Write me a poem about the sea.")]
    public async Task UnrelatedQuestion_ScoresAreRecorded(string question)
    {
        var results = await NoThreshold.RetrieveAsync(question, default);

        output.WriteLine($"UNRELATED Q: {question}");
        foreach (var r in results)
            output.WriteLine($"   {r.Score:F3}  {r.Chunk.SourcePath}  [{r.Chunk.Heading}]");
        Assert.NotEmpty(results);   // measurement only: the threshold is chosen from these numbers
    }

    [Theory]
    [MemberData(nameof(AnswerableQuestions))]
    public async Task DefaultThreshold_KeepsTheRightDocumentForAnswerableQuestions(string question, string expectedSource)
    {
        var results = await new Retriever(fixture.Store, fixture.Embedder).RetrieveAsync(question, default);

        Assert.Contains(results, r => r.Chunk.SourcePath == expectedSource);
    }

    [Theory]
    [InlineData("What is the capital of France?")]
    [InlineData("Who won the football world cup in 2018?")]
    [InlineData("Write me a poem about the sea.")]
    public async Task DefaultThreshold_ReturnsNothingForUnrelatedQuestions(string question)
    {
        var results = await new Retriever(fixture.Store, fixture.Embedder).RetrieveAsync(question, default);

        Assert.Empty(results);
    }

    [Theory]
    [MemberData(nameof(GoldenAnswerable))]
    public async Task GoldenQuestion_DefaultRetriever_FindsTheExpectedDocument_InBothLanguages(string id, string language)
    {
        var q = GoldenQuestions.Answerable().Single(i => i.Id == id);
        var text = GoldenQuestions.Text(q, language);

        var results = await new Retriever(fixture.Store, fixture.Embedder).RetrieveAsync(text, default);

        output.WriteLine($"[{language}] {text}");
        foreach (var r in results) output.WriteLine($"   {r.Score:F3}  {r.Chunk.SourcePath}");
        Assert.Contains(results, r => r.Chunk.SourcePath == q.ExpectedSource);
    }

    [Theory]
    [MemberData(nameof(GoldenUnrelated))]
    public async Task GoldenUnrelatedQuestion_DefaultRetriever_ReturnsNothing_InBothLanguages(string id, string language)
    {
        var q = GoldenQuestions.Unrelated().Single(i => i.Id == id);

        var results = await new Retriever(fixture.Store, fixture.Embedder).RetrieveAsync(GoldenQuestions.Text(q, language), default);

        Assert.Empty(results);
    }

    public static TheoryData<string, string> GoldenAnswerable => GoldenQuestions.AnswerableIdAndLanguage();
    public static TheoryData<string, string> GoldenUnrelated => GoldenQuestions.UnrelatedIdAndLanguage();
}
