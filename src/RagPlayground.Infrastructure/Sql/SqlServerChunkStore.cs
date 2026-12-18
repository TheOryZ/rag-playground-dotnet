using System.Data;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Infrastructure.Sql;

/// <summary>
/// SQL Server 2025 üzerinde <see cref="IChunkStore"/>: yerel VECTOR(n) sütunu (varsayılan 768), VECTOR_DISTANCE ile
/// tam (exact) cosine araması (yaklaşık indeks yok, bkz. ADR-0002). Tüm değerler parametre olarak gönderilir.
/// </summary>
public sealed class SqlServerChunkStore(string connectionString, int embeddingDimensions = 768) : IChunkStore
{
    /// <summary>Embedding sütununun vektör boyutu. Embedding modelini değiştirmek yeni bir veritabanı ve yeniden embedding demektir.</summary>
    public int EmbeddingDimensions { get; } = embeddingDimensions;

    /// <summary>Bağlantı dizesinde adı geçen veritabanı henüz yoksa oluşturur.</summary>
    public static async Task EnsureDatabaseAsync(string connectionString, CancellationToken ct)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var database = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(database))
            throw new ArgumentException("The connection string must name a database (Database=...).", nameof(connectionString));

        builder.InitialCatalog = "master";
        await using var conn = new SqlConnection(builder.ConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(
            """
            IF DB_ID(@n) IS NULL
            BEGIN
                DECLARE @sql nvarchar(400) = N'CREATE DATABASE ' + QUOTENAME(@n);
                EXEC (@sql);
            END
            """, conn);
        cmd.Parameters.AddWithValue("@n", database);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Veritabanını (yoksa) ve tabloları oluşturur. Tekrar tekrar çağrılması güvenlidir.</summary>
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await EnsureDatabaseAsync(connectionString, ct);
        await using var conn = await OpenAsync(ct);
        await using (var cmd = new SqlCommand(ReadSchemaScript(), conn))
            await cmd.ExecuteNonQueryAsync(ct);

        // A table created for another embedding model cannot take these vectors: say so clearly, early.
        await using var check = new SqlCommand(
            "SELECT vector_dimensions FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Chunks') AND name = N'Embedding'", conn);
        var existing = Convert.ToInt32(await check.ExecuteScalarAsync(ct));
        if (existing != EmbeddingDimensions)
            throw new InvalidOperationException(
                $"The database column holds {existing}-dimension vectors, but the configured embedding model produces {EmbeddingDimensions}. " +
                "Use a new database (or drop the old one) and re-ingest the documents.");
    }

    public async Task<bool> ExistsAsync(string sourcePath, int chunkIndex, string contentHash, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Chunks WHERE SourcePath = @p AND ChunkIndex = @i AND ContentHash = @h) THEN 1 ELSE 0 END",
            conn);
        cmd.Parameters.AddWithValue("@p", sourcePath);
        cmd.Parameters.AddWithValue("@i", chunkIndex);
        cmd.Parameters.Add("@h", SqlDbType.Char, 64).Value = contentHash;
        return (int)(await cmd.ExecuteScalarAsync(ct))! == 1;
    }

    public async Task UpsertAsync(Chunk chunk, ReadOnlyMemory<float> embedding, CancellationToken ct)
    {
        EnsureDimensions(embedding);
        await using var conn = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            """
            UPDATE dbo.Chunks
               SET Category = @c, Heading = @heading, Content = @content, ContentHash = @h, Confidential = @conf, Page = @page, Embedding = @e
             WHERE SourcePath = @p AND ChunkIndex = @i;
            IF @@ROWCOUNT = 0
                INSERT INTO dbo.Chunks (SourcePath, Category, Heading, ChunkIndex, Content, ContentHash, Confidential, Page, Embedding)
                VALUES (@p, @c, @heading, @i, @content, @h, @conf, @page, @e);
            """, conn);
        cmd.Parameters.AddWithValue("@p", chunk.SourcePath);
        cmd.Parameters.AddWithValue("@c", chunk.Category);
        cmd.Parameters.AddWithValue("@heading", chunk.Heading);
        cmd.Parameters.AddWithValue("@i", chunk.Index);
        cmd.Parameters.AddWithValue("@content", chunk.Content);
        cmd.Parameters.Add("@h", SqlDbType.Char, 64).Value = chunk.ContentHash;
        cmd.Parameters.Add("@conf", SqlDbType.Bit).Value = chunk.Confidential;
        cmd.Parameters.Add("@page", SqlDbType.Int).Value = chunk.Page is { } page ? page : DBNull.Value;
        cmd.Parameters.Add(VectorParameter("@e", embedding));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteStaleAsync(string sourcePath, int keepCount, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            "DELETE FROM dbo.Chunks WHERE SourcePath = @p AND ChunkIndex >= @k", conn);
        cmd.Parameters.AddWithValue("@p", sourcePath);
        cmd.Parameters.AddWithValue("@k", keepCount);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(
        ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken ct)
    {
        EnsureDimensions(queryEmbedding);
        ArgumentOutOfRangeException.ThrowIfLessThan(topK, 1);

        await using var conn = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            """
            SELECT TOP (@k) SourcePath, Category, Heading, ChunkIndex, Content, ContentHash, Confidential, Page,
                   VECTOR_DISTANCE('cosine', Embedding, @q) AS Distance
              FROM dbo.Chunks
             ORDER BY Distance
            """, conn);
        cmd.Parameters.AddWithValue("@k", topK);
        cmd.Parameters.Add(VectorParameter("@q", queryEmbedding));

        var results = new List<RetrievedChunk>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunk = new Chunk(
                reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetInt32(3), reader.GetString(4), reader.GetString(5).TrimEnd(), reader.GetBoolean(6), reader.IsDBNull(7) ? null : reader.GetInt32(7));
            results.Add(new RetrievedChunk(chunk, 1.0 - reader.GetDouble(8)));
        }
        return results;
    }

    private static SqlParameter VectorParameter(string name, ReadOnlyMemory<float> values) =>
        new(name, SqlDbType.Vector) { Value = new SqlVector<float>(values) };

    private void EnsureDimensions(ReadOnlyMemory<float> embedding)
    {
        if (embedding.Length != EmbeddingDimensions)
            throw new ArgumentException(
                $"Embedding has {embedding.Length} dimensions, but the store expects {EmbeddingDimensions}.", nameof(embedding));
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    private string ReadSchemaScript()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".Sql.schema.sql", StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        return reader.ReadToEnd().Replace("{{DIMENSIONS}}", EmbeddingDimensions.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
