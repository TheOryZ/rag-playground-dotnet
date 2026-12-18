using RagPlayground.Core.Sales;

namespace RagPlayground.Tests.Fakes;

public sealed class FakeSalesStore : ISalesStore
{
    public int Calls;
    public IReadOnlyList<CustomerSales> Customers { get; set; } = [];
    public SalesTotal Total { get; set; } = new(142310.5m, 38);

    public Task<SalesTotal> TotalAsync(DateOnly from, DateOnly to, string? region, string? serviceLine, CancellationToken ct) { Calls++; return Task.FromResult(Total); }
    public Task<IReadOnlyList<RegionSales>> ByRegionAsync(DateOnly from, DateOnly to, CancellationToken ct) { Calls++; return Task.FromResult<IReadOnlyList<RegionSales>>([new("DE", 90000m, 20)]); }
    public Task<IReadOnlyList<CustomerSales>> TopCustomersAsync(DateOnly from, DateOnly to, int limit, CancellationToken ct) { Calls++; return Task.FromResult(Customers); }
}
