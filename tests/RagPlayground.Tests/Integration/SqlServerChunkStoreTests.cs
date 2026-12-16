using Microsoft.Data.SqlClient;
using RagPlayground.Core.Models;
using RagPlayground.Infrastructure.Sql;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Yerel SQL Server 2025 örneğine karşı çalışır. Geçici bir veritabanı (RagPlayground_Test) oluşturur
/// ve sonunda siler. Sunucuyu RAG_TEST_SQL ortam değişkeniyle değiştirebilirsiniz.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlServerChunkStoreTests : IAsyncLifetime
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("RAG_TEST_SQL")
        ?? @"Server=localhost\SQL2025;Database=RagPlayground_Test;Integrated Security=True;TrustServerCertificate=True";

    private readonly SqlServerChunkStore _store = new(ConnectionString);

    public async Task InitializeAsync()
    {
        await SqlServerChunkStore.EnsureDatabaseAsync(ConnectionString, CancellationToken.None);
        await _store.EnsureSchemaAsync(CancellationToken.None);
        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync();
        await new SqlCommand("DELETE FROM dbo.Chunks", conn).ExecuteNonQueryAsync();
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

    private static float[] Vec(params (int Index, float Value)[] parts)
    {
        var v = new float[768];
        foreach (var (i, x) in parts) v[i] = x;
        return v;
    }

    private static Chunk MakeChunk(string path = "hr/a.md", int index = 0, string content = "text", string hash = "h") =>
        new(path, "hr", "Heading", index, content, hash.PadRight(64, '0'));

    [Fact]
    public async Task Search_ReturnsMostSimilarChunkFirst()
    {
        await _store.UpsertAsync(MakeChunk("a.md", 0, "pure-x"), Vec((0, 1f)), default);
        await _store.UpsertAsync(MakeChunk("b.md", 0, "pure-y"), Vec((1, 1f)), default);
        await _store.UpsertAsync(MakeChunk("c.md", 0, "mostly-x"), Vec((0, 0.9f), (1, 0.1f)), default);

        var results = await _store.SearchAsync(Vec((0, 1f)), topK: 3, default);

        Assert.Equal(new[] { "pure-x", "mostly-x", "pure-y" }, results.Select(r => r.Chunk.Content));
        Assert.Equal(1.0, results[0].Score, precision: 4);
        Assert.True(results[0].Score > results[1].Score && results[1].Score > results[2].Score);
        Assert.Equal(0.0, results[2].Score, precision: 4);   // orthogonal vectors
    }

    [Fact]
    public async Task Search_RespectsTopK_AndEmptyTableReturnsEmpty()
    {
        Assert.Empty(await _store.SearchAsync(Vec((0, 1f)), 5, default));

        for (var i = 0; i < 4; i++)
            await _store.UpsertAsync(MakeChunk("a.md", i), Vec((i, 1f)), default);

        Assert.Equal(2, (await _store.SearchAsync(Vec((0, 1f)), 2, default)).Count);
    }

    [Fact]
    public async Task Upsert_SameSourceAndIndex_UpdatesInsteadOfDuplicating()
    {
        await _store.UpsertAsync(MakeChunk("a.md", 0, "old", "h1"), Vec((0, 1f)), default);
        await _store.UpsertAsync(MakeChunk("a.md", 0, "new", "h2"), Vec((0, 1f)), default);

        var results = await _store.SearchAsync(Vec((0, 1f)), 10, default);

        var only = Assert.Single(results);
        Assert.Equal("new", only.Chunk.Content);
    }

    [Fact]
    public async Task Upsert_WrongEmbeddingDimension_ThrowsArgumentException()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            _store.UpsertAsync(MakeChunk(), new float[512], default));
        Assert.Contains("768", ex.Message);
    }

    [Fact]
    public async Task ExistsAsync_IsTrueOnlyForMatchingSourceIndexAndHash()
    {
        var chunk = MakeChunk("a.md", 2, "x", "abc");
        await _store.UpsertAsync(chunk, Vec((0, 1f)), default);

        Assert.True(await _store.ExistsAsync("a.md", 2, chunk.ContentHash, default));
        Assert.False(await _store.ExistsAsync("a.md", 2, "different".PadRight(64, '0'), default));
        Assert.False(await _store.ExistsAsync("a.md", 3, chunk.ContentHash, default));
        Assert.False(await _store.ExistsAsync("other.md", 2, chunk.ContentHash, default));
    }

    [Fact]
    public async Task RoundTrip_PreservesAllFields_IncludingNonAsciiText()
    {
        var chunk = new Chunk("hr/çalışma.md", "hr", "Günlük ücret > Ödeme", 7, "Günlük ücret 45 ₺, İstanbul — şğüöçı", "f".PadRight(64, 'f'));
        await _store.UpsertAsync(chunk, Vec((5, 1f)), default);

        var found = (await _store.SearchAsync(Vec((5, 1f)), 1, default)).Single().Chunk;

        Assert.Equal(chunk, found);
    }

    [Fact]
    public async Task DeleteStaleAsync_RemovesOnlyHigherIndexesOfThatSource()
    {
        for (var i = 0; i < 4; i++) await _store.UpsertAsync(MakeChunk("a.md", i), Vec((i, 1f)), default);
        await _store.UpsertAsync(MakeChunk("b.md", 3), Vec((9, 1f)), default);

        await _store.DeleteStaleAsync("a.md", keepCount: 2, default);

        var left = (await _store.SearchAsync(Vec((0, 1f)), 10, default)).Select(r => (r.Chunk.SourcePath, r.Chunk.Index));
        Assert.Equivalent(new[] { ("a.md", 0), ("a.md", 1), ("b.md", 3) }, left);
    }

    [Fact]
    public async Task EnsureSchema_CanBeCalledTwice()
    {
        await _store.EnsureSchemaAsync(default);
        await _store.EnsureSchemaAsync(default);
    }

    [Fact]
    public async Task Search_WithQuotesInData_IsNotVulnerableToSqlInjection()
    {
        var evil = MakeChunk("a'; DROP TABLE dbo.Chunks;--.md", 0, "x'); DELETE FROM dbo.Chunks;--");
        await _store.UpsertAsync(evil, Vec((0, 1f)), default);

        var results = await _store.SearchAsync(Vec((0, 1f)), 5, default);

        Assert.Equal(evil, Assert.Single(results).Chunk);
    }

    [Fact]
    public async Task ConfidentialFlag_RoundTrips_ThroughUpsertAndSearch()
    {
        await _store.UpsertAsync(MakeChunk("hr/salary.md", 0, "secret") with { Confidential = true }, Vec((0, 1f)), default);
        await _store.UpsertAsync(MakeChunk("hr/leave.md", 0, "public"), Vec((1, 1f)), default);

        var results = await _store.SearchAsync(Vec((0, 1f)), topK: 2, default);

        Assert.True(results.Single(r => r.Chunk.Content == "secret").Chunk.Confidential);
        Assert.False(results.Single(r => r.Chunk.Content == "public").Chunk.Confidential);
    }

    [Fact]
    public async Task Upsert_CanChangeTheConfidentialFlag_OfAnExistingChunk()
    {
        await _store.UpsertAsync(MakeChunk("hr/a.md", 0, "text", "h1"), Vec((0, 1f)), default);
        await _store.UpsertAsync(MakeChunk("hr/a.md", 0, "text", "h2") with { Confidential = true }, Vec((0, 1f)), default);

        var results = await _store.SearchAsync(Vec((0, 1f)), topK: 1, default);

        Assert.True(Assert.Single(results).Chunk.Confidential);
    }

    [Fact]
    public async Task Page_RoundTrips_ThroughUpsertAndSearch_AndNullStaysNull()
    {
        await _store.UpsertAsync(MakeChunk("docs/a.pdf", 0, "on page seven") with { Page = 7 }, Vec((0, 1f)), default);
        await _store.UpsertAsync(MakeChunk("docs/b.md", 0, "no page"), Vec((1, 1f)), default);

        var results = await _store.SearchAsync(Vec((0, 1f)), topK: 2, default);

        Assert.Equal(7, results.Single(r => r.Chunk.Content == "on page seven").Chunk.Page);
        Assert.Null(results.Single(r => r.Chunk.Content == "no page").Chunk.Page);
    }

    [Fact]
    public async Task Upsert_CanChangeThePage_OfAnExistingChunk()
    {
        await _store.UpsertAsync(MakeChunk("docs/a.pdf", 0, "text", "h1") with { Page = 2 }, Vec((0, 1f)), default);
        await _store.UpsertAsync(MakeChunk("docs/a.pdf", 0, "text", "h2") with { Page = 3 }, Vec((0, 1f)), default);

        Assert.Equal(3, Assert.Single(await _store.SearchAsync(Vec((0, 1f)), topK: 1, default)).Chunk.Page);
    }
}
