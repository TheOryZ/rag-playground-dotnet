namespace RagPlayground.Core.Sales;

/// <summary>Sahte satış verisindeki bilinen bölge ve hizmet hattı değerleri; araç argümanları yalnızca bunlardan biri olabilir.</summary>
public static class SalesCatalog
{
    public static readonly string[] Regions = ["DE", "PL", "TR", "NL"];
    public static readonly string[] ServiceLines = ["Express", "Standard", "Freight", "ColdChain", "Customs"];
}
