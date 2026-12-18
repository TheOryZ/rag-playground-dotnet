namespace RagPlayground.Core.Sales;

/// <summary>Sahte satış verisini veritabanına (yeniden) yükler. Tekrar çalıştırmak aynı sonucu verir.</summary>
public interface ISalesSeeder
{
    Task<(int Orders, int Customers)> SeedAsync(CancellationToken ct);
}
