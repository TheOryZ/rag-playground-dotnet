namespace RagPlayground.Core.Sales;

/// <summary>
/// Satış verisine salt okunur, parametreli erişim (ADR-0007: serbest SQL yok). Tarih aralıkları iki ucu dahildir.
/// Doğrulama (aralık, sınırlar, bilinen değerler) araçlarda yapılır; bu arayüze yalnızca geçerli değerler gelir.
/// </summary>
public interface ISalesStore
{
    Task<SalesTotal> TotalAsync(DateOnly from, DateOnly to, string? region, string? serviceLine, CancellationToken ct);

    Task<IReadOnlyList<RegionSales>> ByRegionAsync(DateOnly from, DateOnly to, CancellationToken ct);

    /// <summary>En çok <paramref name="limit"/> müşteri, toplam tutara göre azalan sırada.</summary>
    Task<IReadOnlyList<CustomerSales>> TopCustomersAsync(DateOnly from, DateOnly to, int limit, CancellationToken ct);
}
