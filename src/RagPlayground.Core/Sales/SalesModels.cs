namespace RagPlayground.Core.Sales;

public sealed record SalesTotal(decimal Amount, int Orders);

public sealed record RegionSales(string Region, decimal Amount, int Orders);

public sealed record CustomerSales(string Customer, decimal Amount, int Orders);
