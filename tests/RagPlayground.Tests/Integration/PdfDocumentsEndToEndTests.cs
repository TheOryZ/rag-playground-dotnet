using Microsoft.Data.SqlClient;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Infrastructure.Sql;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// PDF uçtan uca (ADR-0009): gerçek .pdf → çıkarıcı → parçalayıcı → gerçek bge-m3 → SQL Server → geri getirme → kaynak gösterimi (sayfa).
/// Kendi geçici veritabanını kullanır.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PdfDocumentsEndToEndTests : IAsyncLifetime
{
    private const string Database = "RagPlayground_Test_Pdf";
    private const string Server = @"Server=localhost\SQL2025;Integrated Security=True;TrustServerCertificate=True;Database=";

    private readonly string _root = Directory.CreateTempSubdirectory("rag-pdf-e2e-").FullName;
    private readonly SqlServerChunkStore _store = new(Server + Database, RetrievalEndToEndFixture.Ollama.EmbeddingDimensions);
    private readonly Retriever _retriever;
    private readonly IngestionService _ingestion;

    public PdfDocumentsEndToEndTests()
    {
        var embedder = OllamaClients.CreateEmbeddingGenerator(RetrievalEndToEndFixture.Ollama);
        _retriever = new Retriever(_store, embedder);
        _ingestion = new IngestionService(_store, embedder, extractors: [new PdfExtractor()]);
    }

    public async Task InitializeAsync()
    {
        await SqlServerChunkStore.EnsureDatabaseAsync(Server + Database, default);
        await _store.EnsureSchemaAsync(default);
        Directory.CreateDirectory(Path.Combine(_root, "operations"));
        Directory.CreateDirectory(Path.Combine(_root, "hr"));

        new PdfBuilder()
            .AddPage(p =>
            {
                p.Line("Depot Facilities Guide", 22, 50, 790);
                p.Line("Cafeteria", 15, 50, 750);
                var y = p.Paragraph(50, 725, 11, "The depot cafeteria opens at 07:45 on weekdays and closes at 15:30.", "Hot meals are served until 14:00.");
                p.Paragraph(50, y, 11, "Vending machines in the lobby are available around the clock for all depot staff.");
            })
            .AddPage(p =>
            {
                p.Line("Visitor parking", 15, 50, 790);
                var y = p.Paragraph(50, 765, 11, "Visitors must register at the gate. The maximum stay depends on the parking zone.", "Zone A allows 2 hours, zone B allows 4 hours and zone C allows 8 hours.");
                p.Paragraph(50, y, 11, "Vehicles that exceed the maximum stay are reported to the gate office on the same day.");
            })
            .Save(Path.Combine(_root, "operations", "facilities-guide.pdf"));
        new PdfBuilder()
            .AddPage(p =>
            {
                p.Line("Management bonus pool 2026", 20, 50, 790);
                p.Paragraph(50, 760, 11, "The management bonus pool for 2026 is EUR 480,000, shared by the five directors.");
            })
            .Save(Path.Combine(_root, "hr", "bonus-pool.pdf"));
        File.WriteAllText(Path.Combine(_root, "hr", "bonus-pool.pdf.meta"), "---\nconfidentiality: confidential\n---\n");
    }

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        await using var conn = new SqlConnection(Server + "master");
        await conn.OpenAsync();
        var cmd = new SqlCommand(
            """
            IF DB_ID(@n) IS NOT NULL
            BEGIN
                DECLARE @sql nvarchar(800) = N'ALTER DATABASE ' + QUOTENAME(@n) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + QUOTENAME(@n);
                EXEC (@sql);
            END
            """, conn);
        cmd.Parameters.AddWithValue("@n", Database);
        await cmd.ExecuteNonQueryAsync();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task APdfIsFound_WithItsHeadingPathAndPage()
    {
        Assert.Equal(2, (await _ingestion.IngestAsync(_root, default)).Documents);

        var cafeteria = (await _retriever.RetrieveAsync("When does the cafeteria open?", default)).First();
        Assert.Equal("operations/facilities-guide.pdf", cafeteria.Chunk.SourcePath);
        Assert.Equal(1, cafeteria.Chunk.Page);
        Assert.Contains("Cafeteria", cafeteria.Chunk.Heading);
        Assert.Contains("07:45", cafeteria.Chunk.Content);

        var parking = (await _retriever.RetrieveAsync("How many hours may a visitor stay in parking zone B?", default)).First();
        Assert.Equal(2, parking.Chunk.Page);
        Assert.Contains("zone B allows 4 hours", parking.Chunk.Content);
    }

    [Fact]
    public async Task TheAnswer_CitesTheSourceWithItsPage()
    {
        await _ingestion.IngestAsync(_root, default);
        var answerer = new RagAnswerer(_retriever, new FakeChatClient("4 hours"));

        var answer = await answerer.AskAsync("How many hours may a visitor stay in parking zone B?", default);

        Assert.Equal(["operations/facilities-guide.pdf (p. 2)"], answer.Sources);
    }

    [Fact]
    public async Task TheSidecarMarker_IsStoredForAPdf()
    {
        await _ingestion.IngestAsync(_root, default);

        var bonus = (await _retriever.RetrieveAsync("What is the management bonus pool for 2026?", default)).First();

        Assert.Equal("hr/bonus-pool.pdf", bonus.Chunk.SourcePath);
        Assert.True(bonus.Chunk.Confidential);
        Assert.Equal(1, bonus.Chunk.Page);
    }

    [Fact]
    public async Task IngestingTwice_SkipsEveryUnchangedChunk()
    {
        var first = await _ingestion.IngestAsync(_root, default);
        var second = await _ingestion.IngestAsync(_root, default);

        Assert.Equal(first.Chunks, second.Skipped);
    }
}
