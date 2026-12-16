using Microsoft.Data.SqlClient;
using RagPlayground.Core.Models;
using RagPlayground.Infrastructure.Sql;

namespace RagPlayground.Tests.Integration;

/// <summary>Eski şemadan (Confidential sütunu yok) geçiş: sütun eklenir, eski satırlar gizli DEĞİL sayılır, veri kaybolmaz. Kendi geçici veritabanını kullanır.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerSchemaMigrationTests : IAsyncLifetime
{
    private const string Database = "RagPlayground_Test_Migration";
    private const string Server = @"Server=localhost\SQL2025;Integrated Security=True;TrustServerCertificate=True;Database=";

    public async Task InitializeAsync()
    {
        await SqlServerChunkStore.EnsureDatabaseAsync(Server + Database, CancellationToken.None);
        await using var conn = new SqlConnection(Server + Database);
        await conn.OpenAsync();
        await new SqlCommand(
            """
            IF OBJECT_ID(N'dbo.Chunks', N'U') IS NOT NULL DROP TABLE dbo.Chunks;
            CREATE TABLE dbo.Chunks
            (
                Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_Chunks PRIMARY KEY,
                SourcePath nvarchar(400) NOT NULL, Category nvarchar(50) NOT NULL, Heading nvarchar(400) NOT NULL,
                ChunkIndex int NOT NULL, Content nvarchar(max) NOT NULL, ContentHash char(64) NOT NULL,
                Embedding vector(768) NOT NULL, CONSTRAINT UQ_Chunks_Source_Index UNIQUE (SourcePath, ChunkIndex)
            );
            INSERT INTO dbo.Chunks (SourcePath, Category, Heading, ChunkIndex, Content, ContentHash, Embedding)
            VALUES (N'hr/old.md', N'hr', N'H', 0, N'old content', REPLICATE('a', 64), CAST('[' + REPLICATE('0,', 767) + '0]' AS vector(768)));
            """, conn).ExecuteNonQueryAsync();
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
    }

    [Fact]
    public async Task EnsureSchema_AddsTheConfidentialAndPageColumns_AndKeepsOldRows()
    {
        var store = new SqlServerChunkStore(Server + Database);

        await store.EnsureSchemaAsync(default);
        await store.EnsureSchemaAsync(default);                       // idempotent

        var query = new float[768]; query[0] = 1f;
        var results = await store.SearchAsync(query, 5, default);
        var old = Assert.Single(results).Chunk;
        Assert.Equal("old content", old.Content);
        Assert.False(old.Confidential);
        Assert.Null(old.Page);                                        // old rows have no page
    }
}
