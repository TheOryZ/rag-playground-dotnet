using Microsoft.Data.SqlClient;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Infrastructure.Sql;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Word belgeleri uçtan uca (ADR-0008): gerçek .docx dosyaları → çıkarıcı → parçalayıcı → gerçek bge-m3 → SQL Server → geri getirme.
/// Başlık yolu, tablo, yan dosyadan gelen gizlilik işareti ve ikinci yüklemede "değişmedi" atlaması doğrulanır. Kendi geçici veritabanını kullanır.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WordDocumentsEndToEndTests : IAsyncLifetime
{
    private const string Database = "RagPlayground_Test_Word";
    private const string Server = @"Server=localhost\SQL2025;Integrated Security=True;TrustServerCertificate=True;Database=";

    private readonly string _root = Directory.CreateTempSubdirectory("rag-word-e2e-").FullName;
    private readonly SqlServerChunkStore _store = new(Server + Database, RetrievalEndToEndFixture.Ollama.EmbeddingDimensions);
    private readonly Retriever _retriever;
    private readonly IngestionService _ingestion;

    public WordDocumentsEndToEndTests()
    {
        var embedder = OllamaClients.CreateEmbeddingGenerator(RetrievalEndToEndFixture.Ollama);
        _retriever = new Retriever(_store, embedder);
        _ingestion = new IngestionService(_store, embedder, extractors: [new DocxExtractor()]);
    }

    public async Task InitializeAsync()
    {
        await SqlServerChunkStore.EnsureDatabaseAsync(Server + Database, default);
        await _store.EnsureSchemaAsync(default);

        Directory.CreateDirectory(Path.Combine(_root, "operations"));
        Directory.CreateDirectory(Path.Combine(_root, "hr"));
        new DocxBuilder()
            .Paragraph("Depot Facilities Guide", "Title")
            .Paragraph("Cafeteria", "Heading2")
            .Paragraph("The depot cafeteria opens at 07:45 on weekdays and closes at 15:30.")
            .Paragraph("Visitor parking", "Heading2")
            .Paragraph("Visitors must register at the gate. The maximum stay depends on the parking zone.")
            .Table(["Zone", "Maximum stay"], ["A", "2 hours"], ["B", "4 hours"], ["C", "8 hours"])
            .Save(Path.Combine(_root, "operations", "facilities-guide.docx"));
        new DocxBuilder()
            .Paragraph("Management bonus pool 2026", "Title")
            .Paragraph("The management bonus pool for 2026 is EUR 480,000, shared by the five directors.")
            .Save(Path.Combine(_root, "hr", "bonus-pool.docx"));
        File.WriteAllText(Path.Combine(_root, "hr", "bonus-pool.docx.meta"), "---\nconfidentiality: confidential\n---\n");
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
    public async Task WordDocuments_AreIngested_FoundByQuestion_WithTheirHeadingPath_AndTables()
    {
        var result = await _ingestion.IngestAsync(_root, default);
        Assert.Equal(2, result.Documents);

        var cafeteria = (await _retriever.RetrieveAsync("When does the cafeteria open?", default)).First();
        Assert.Equal("operations/facilities-guide.docx", cafeteria.Chunk.SourcePath);
        Assert.Equal("Depot Facilities Guide > Cafeteria", cafeteria.Chunk.Heading);
        Assert.Contains("07:45", cafeteria.Chunk.Content);
        Assert.False(cafeteria.Chunk.Confidential);

        var parking = (await _retriever.RetrieveAsync("How long may a visitor stay in parking zone B?", default)).First();
        Assert.Equal("operations/facilities-guide.docx", parking.Chunk.SourcePath);
        Assert.Contains("| B | 4 hours |", parking.Chunk.Content);
    }

    [Fact]
    public async Task TheSidecarMarker_IsStoredWithTheChunks_ForAWordDocument()
    {
        await _ingestion.IngestAsync(_root, default);

        var bonus = (await _retriever.RetrieveAsync("What is the management bonus pool for 2026?", default)).First();

        Assert.Equal("hr/bonus-pool.docx", bonus.Chunk.SourcePath);
        Assert.True(bonus.Chunk.Confidential);
    }

    [Fact]
    public async Task IngestingTwice_SkipsEveryUnchangedChunk()
    {
        var first = await _ingestion.IngestAsync(_root, default);
        var second = await _ingestion.IngestAsync(_root, default);

        Assert.Equal(0, first.Skipped);
        Assert.Equal(first.Chunks, second.Skipped);
    }
}
