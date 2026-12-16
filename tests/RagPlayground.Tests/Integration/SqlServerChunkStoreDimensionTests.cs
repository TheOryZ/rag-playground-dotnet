using Microsoft.Data.SqlClient;
using RagPlayground.Core.Models;
using RagPlayground.Infrastructure.Sql;

namespace RagPlayground.Tests.Integration;

/// <summary>Vektör boyutu yapılandırılabilir (bge-m3 1024 kullanır). Kendi geçici veritabanını kullanır.</summary>
[Trait("Category", "Integration")]
public sealed class SqlServerChunkStoreDimensionTests : IAsyncLifetime
{
    private const string ConnectionString =
        @"Server=localhost\SQL2025;Database=RagPlayground_Test1024;Integrated Security=True;TrustServerCertificate=True";

    private readonly SqlServerChunkStore _store = new(ConnectionString, embeddingDimensions: 1024);

    public async Task InitializeAsync() => await _store.EnsureSchemaAsync(default);

    public async Task DisposeAsync()
    {
        SqlConnection.ClearAllPools();
        var builder = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        await using var conn = new SqlConnection(builder.ConnectionString);
        await conn.OpenAsync();
        await new SqlCommand(
            """
            IF DB_ID('RagPlayground_Test1024') IS NOT NULL
            BEGIN
                ALTER DATABASE [RagPlayground_Test1024] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [RagPlayground_Test1024];
            END
            """, conn).ExecuteNonQueryAsync();
    }

    private static Chunk Chunk() => new("a.md", "hr", "H", 0, "text", "h".PadRight(64, '0'));

    [Fact]
    public async Task ConfiguredDimension_IsUsedForTheColumn_AndRoundTrips()
    {
        var vector = new float[1024];
        vector[7] = 1f;
        await _store.UpsertAsync(Chunk(), vector, default);

        var results = await _store.SearchAsync(vector, 1, default);

        Assert.Equal(1.0, Assert.Single(results).Score, precision: 4);
    }

    [Fact]
    public async Task EnsureSchema_WhenTheExistingColumnHasAnotherSize_ThrowsAClearError()
    {
        var oldConfiguration = new SqlServerChunkStore(ConnectionString, embeddingDimensions: 768);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => oldConfiguration.EnsureSchemaAsync(default));

        Assert.Contains("1024", ex.Message);   // what the database has
        Assert.Contains("768", ex.Message);    // what the configuration expects
        Assert.Contains("re-ingest", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VectorOfAnotherSize_IsRejectedWithTheConfiguredNumber()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => _store.UpsertAsync(Chunk(), new float[768], default));

        Assert.Contains("1024", ex.Message);
    }
}
