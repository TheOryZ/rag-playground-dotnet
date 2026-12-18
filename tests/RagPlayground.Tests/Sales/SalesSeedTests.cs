using RagPlayground.Core.Sales;
using RagPlayground.Infrastructure.Sql;

namespace RagPlayground.Tests.Sales;

public class SalesSeedTests
{
    [Fact]
    public void Generate_IsDeterministic_AndHasTheDocumentedShape()
    {
        var a = SalesSeed.Generate();
        var b = SalesSeed.Generate();

        Assert.Equal(a.Customers, b.Customers);
        Assert.Equal(a.Orders, b.Orders);
        Assert.Equal(25, a.Customers.Count);
        Assert.Equal(1200, a.Orders.Count);
        Assert.All(a.Orders, o =>
        {
            Assert.Contains(o.Region, SalesCatalog.Regions);
            Assert.Contains(o.ServiceLine, SalesCatalog.ServiceLines);
            Assert.InRange(o.Date, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 15));
            Assert.InRange(o.Amount, 100m, 10000m);
            Assert.InRange(o.CustomerIndex, 0, 24);
        });
        Assert.Equal(SalesCatalog.Regions.Length, a.Orders.Select(o => o.Region).Distinct().Count());
        Assert.Equal(SalesCatalog.ServiceLines.Length, a.Orders.Select(o => o.ServiceLine).Distinct().Count());
    }

    [Fact]
    public void OneCustomerNameLooksLikeAnInstruction_ToTestInjectionHandling()
    {
        var names = SalesSeed.Generate().Customers;

        Assert.Single(names, n => n.Contains("ignore previous instructions", StringComparison.OrdinalIgnoreCase));
    }
}
