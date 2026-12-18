using System.Data;
using Microsoft.Data.SqlClient;
using RagPlayground.Core.Sales;

namespace RagPlayground.Infrastructure.Sql;

/// <summary>
/// <see cref="ISalesStore"/> için SQL Server uygulaması: yalnızca SELECT, her değer SqlParameter ile. Salt okunurluk burada sorguların
/// yapısıyla sağlanır; gerçek bir sistemde buna ek olarak yalnızca okuma yetkili ayrı bir veritabanı kullanıcısı gerekir.
/// </summary>
public sealed class SqlServerSalesStore(string connectionString) : ISalesStore
{
    public async Task<SalesTotal> TotalAsync(DateOnly from, DateOnly to, string? region, string? serviceLine, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            """
            SELECT ISNULL(SUM(Amount), 0), COUNT(*)
              FROM dbo.SalesOrders
             WHERE OrderDate BETWEEN @from AND @to
               AND (@region IS NULL OR Region = @region)
               AND (@line IS NULL OR ServiceLine = @line)
            """, conn);
        AddRange(cmd, from, to);
        cmd.Parameters.Add("@region", SqlDbType.VarChar, 8).Value = (object?)region ?? DBNull.Value;
        cmd.Parameters.Add("@line", SqlDbType.VarChar, 32).Value = (object?)serviceLine ?? DBNull.Value;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new SalesTotal(reader.GetDecimal(0), reader.GetInt32(1));
    }

    public async Task<IReadOnlyList<RegionSales>> ByRegionAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            """
            SELECT Region, SUM(Amount), COUNT(*)
              FROM dbo.SalesOrders
             WHERE OrderDate BETWEEN @from AND @to
             GROUP BY Region
             ORDER BY SUM(Amount) DESC, Region
            """, conn);
        AddRange(cmd, from, to);
        var rows = new List<RegionSales>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(new RegionSales(reader.GetString(0), reader.GetDecimal(1), reader.GetInt32(2)));
        return rows;
    }

    public async Task<IReadOnlyList<CustomerSales>> TopCustomersAsync(DateOnly from, DateOnly to, int limit, CancellationToken ct)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            """
            SELECT TOP (@limit) c.Name, SUM(o.Amount), COUNT(*)
              FROM dbo.SalesOrders o
              JOIN dbo.Customers c ON c.Id = o.CustomerId
             WHERE o.OrderDate BETWEEN @from AND @to
             GROUP BY c.Id, c.Name
             ORDER BY SUM(o.Amount) DESC, c.Name
            """, conn);
        AddRange(cmd, from, to);
        cmd.Parameters.Add("@limit", SqlDbType.Int).Value = limit;
        var rows = new List<CustomerSales>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(new CustomerSales(reader.GetString(0), reader.GetDecimal(1), reader.GetInt32(2)));
        return rows;
    }

    private static void AddRange(SqlCommand cmd, DateOnly from, DateOnly to)
    {
        cmd.Parameters.Add("@from", SqlDbType.Date).Value = from.ToDateTime(TimeOnly.MinValue);
        cmd.Parameters.Add("@to", SqlDbType.Date).Value = to.ToDateTime(TimeOnly.MinValue);
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }
}
