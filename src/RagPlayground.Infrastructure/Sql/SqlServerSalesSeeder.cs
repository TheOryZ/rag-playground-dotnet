using RagPlayground.Core.Sales;

namespace RagPlayground.Infrastructure.Sql;

public sealed class SqlServerSalesSeeder(string connectionString) : ISalesSeeder
{
    public Task<(int Orders, int Customers)> SeedAsync(CancellationToken ct) => SalesSeed.RunAsync(connectionString, ct);
}
