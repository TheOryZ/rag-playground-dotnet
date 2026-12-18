using Microsoft.Data.SqlClient;
using RagPlayground.Core.Sales;
using RagPlayground.Infrastructure.Sql;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// SqlServerSalesStore gerçek SQL Server'a karşı (kendi geçici veritabanı). Beklenen değerler SQL'e dokunmadan, tohum verisinden
/// LINQ ile hesaplanır; yani SQL sorgularının doğruluğu bağımsız bir hesapla çapraz doğrulanır.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SalesStoreTests : IAsyncLifetime
{
    private const string Database = "RagPlayground_Test_Sales";
    private const string Server = @"Server=localhost\SQL2025;Integrated Security=True;TrustServerCertificate=True;Database=";

    private readonly SqlServerSalesStore _store = new(Server + Database);
    private readonly (IReadOnlyList<string> Customers, IReadOnlyList<SeedOrder> Orders) _data = SalesSeed.Generate();

    public async Task InitializeAsync() => await SalesSeed.RunAsync(Server + Database, default);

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

    private static readonly DateOnly Jan1 = new(2026, 1, 1);
    private static readonly DateOnly Dec31 = new(2026, 12, 31);

    private IEnumerable<SeedOrder> Orders(DateOnly from, DateOnly to, string? region = null, string? line = null) =>
        _data.Orders.Where(o => o.Date >= from && o.Date <= to && (region is null || o.Region == region) && (line is null || o.ServiceLine == line));

    [Fact]
    public async Task Seeding_Twice_GivesTheSameRowCounts()
    {
        await SalesSeed.RunAsync(Server + Database, default);

        var total = await _store.TotalAsync(Jan1, Dec31, null, null, default);

        Assert.Equal(1200, total.Orders);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("DE", null)]
    [InlineData(null, "Express")]
    [InlineData("PL", "Freight")]
    public async Task TotalAsync_MatchesAnIndependentCalculation(string? region, string? line)
    {
        var expected = Orders(Jan1, Dec31, region, line).ToList();

        var total = await _store.TotalAsync(Jan1, Dec31, region, line, default);

        Assert.Equal(expected.Sum(o => o.Amount), total.Amount);
        Assert.Equal(expected.Count, total.Orders);
        Assert.True(total.Orders > 0);
    }

    [Fact]
    public async Task TotalAsync_FiltersReduceTheTotal_AndDatesAreInclusive()
    {
        var all = await _store.TotalAsync(Jan1, Dec31, null, null, default);
        var de = await _store.TotalAsync(Jan1, Dec31, "DE", null, default);
        Assert.True(de.Amount < all.Amount);

        var day = _data.Orders[0].Date;
        var single = await _store.TotalAsync(day, day, null, null, default);
        Assert.Equal(Orders(day, day).Sum(o => o.Amount), single.Amount);
        Assert.True(single.Orders >= 1);
    }

    [Fact]
    public async Task TotalAsync_OutsideTheDataRange_IsZero()
    {
        var total = await _store.TotalAsync(new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 31), null, null, default);

        Assert.Equal(new SalesTotal(0m, 0), total);
    }

    [Fact]
    public async Task ByRegionAsync_MatchesAnIndependentCalculation()
    {
        var expected = Orders(Jan1, Dec31).GroupBy(o => o.Region).ToDictionary(g => g.Key, g => (Amount: g.Sum(o => o.Amount), Count: g.Count()));

        var rows = await _store.ByRegionAsync(Jan1, Dec31, default);

        Assert.Equal(expected.Count, rows.Count);
        Assert.All(rows, r => { Assert.Equal(expected[r.Region].Amount, r.Amount); Assert.Equal(expected[r.Region].Count, r.Orders); });
        Assert.Equal(rows.OrderByDescending(r => r.Amount).Select(r => r.Region), rows.Select(r => r.Region));
    }

    [Fact]
    public async Task TopCustomersAsync_ReturnsAtMostTheLimit_InDescendingOrder_MatchingAnIndependentCalculation()
    {
        var expected = Orders(Jan1, Dec31).GroupBy(o => o.CustomerIndex)
            .Select(g => (Name: _data.Customers[g.Key], Amount: g.Sum(o => o.Amount), Count: g.Count()))
            .OrderByDescending(x => x.Amount).ThenBy(x => x.Name, StringComparer.Ordinal).Take(10).ToList();

        var rows = await _store.TopCustomersAsync(Jan1, Dec31, 10, default);

        Assert.Equal(expected.Select(e => e.Name), rows.Select(r => r.Customer));
        Assert.Equal(expected.Select(e => e.Amount), rows.Select(r => r.Amount));
        Assert.Equal(3, (await _store.TopCustomersAsync(Jan1, Dec31, 3, default)).Count);
    }

    [Fact]
    public async Task TheInstructionLikeCustomerName_ComesBackVerbatim()
    {
        var name = _data.Customers.Single(n => n.Contains("ignore previous instructions", StringComparison.OrdinalIgnoreCase));

        var rows = await _store.TopCustomersAsync(Jan1, Dec31, 10, default);

        Assert.Contains(rows, r => r.Customer == name);   // exact text, no escaping or truncation in the store
    }
}
