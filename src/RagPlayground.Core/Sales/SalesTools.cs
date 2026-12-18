using System.ComponentModel;
using System.Globalization;
using System.Text;
using RagPlayground.Core.Answering;

namespace RagPlayground.Core.Sales;

/// <summary>
/// Ajana verilen satış araçları (ADR-0007, tasarım 2026-12-18): sabit, parametreli, salt okunur, sınırlı. Model yalnızca araç ve
/// argüman seçer. Argümanlar burada doğrulanır; hatalı çağrı istisna değil kısa bir "Error: ..." metni döndürür ki model düzeltebilsin.
/// Sonuç, müşteri adı gibi serbest metin içerebileceği için &lt;tool_result&gt; içinde VERİ olarak işaretlenir ve '&lt;' kaçırılır
/// (<see cref="Answering.PromptBuilder"/> ile aynı savunma).
/// </summary>
public sealed class SalesTools(ISalesStore store, ToolEvidence evidence)
{
    public const int MaxRangeDays = 400;
    public const int MaxCustomers = 10;

    [Description("Total sales amount (EUR) and number of orders between two dates (inclusive), optionally for one region and/or one service line. " +
                 "Dates are ISO yyyy-MM-dd. Regions: DE, PL, TR, NL. Service lines: Express, Standard, Freight, ColdChain, Customs. Range at most 400 days.")]
    public async Task<string> GetSalesTotal(
        [Description("Start date, yyyy-MM-dd")] string from,
        [Description("End date, yyyy-MM-dd")] string to,
        [Description("Optional region code")] string? region = null,
        [Description("Optional service line")] string? serviceLine = null,
        CancellationToken ct = default)
    {
        const string tool = nameof(GetSalesTotal);
        if (!TryRange(from, to, out var f, out var t, out var error)) return error;
        if (!TryCatalog(region, SalesCatalog.Regions, "region", out var reg, out error)) return error;
        if (!TryCatalog(serviceLine, SalesCatalog.ServiceLines, "serviceLine", out var line, out error)) return error;

        return await RunAsync(tool, Arguments(f, t, ("region", reg), ("serviceLine", line)), async () =>
        {
            var total = await store.TotalAsync(f, t, reg, line, ct);
            var scope = string.Join(", ", new[] { reg is null ? null : $"region {reg}", line is null ? null : $"service line {line}" }.Where(s => s is not null));
            return $"Total sales {f:yyyy-MM-dd} to {t:yyyy-MM-dd}{(scope.Length > 0 ? $" ({scope})" : "")}: {Money(total.Amount)} in {total.Orders} orders.";
        });
    }

    [Description("Sales amount (EUR) and number of orders for every region between two dates (inclusive). Dates are ISO yyyy-MM-dd. Range at most 400 days.")]
    public async Task<string> SalesByRegion(
        [Description("Start date, yyyy-MM-dd")] string from,
        [Description("End date, yyyy-MM-dd")] string to,
        CancellationToken ct = default)
    {
        if (!TryRange(from, to, out var f, out var t, out var error)) return error;

        return await RunAsync(nameof(SalesByRegion), Arguments(f, t), async () =>
        {
            var rows = await store.ByRegionAsync(f, t, ct);
            return rows.Count == 0
                ? $"No sales {f:yyyy-MM-dd} to {t:yyyy-MM-dd}."
                : $"Sales by region {f:yyyy-MM-dd} to {t:yyyy-MM-dd}:\n" +
                  string.Join("\n", rows.Select(r => $"{Escape(r.Region)}: {Money(r.Amount)} ({r.Orders} orders)"));
        });
    }

    [Description("The top customers by total sales amount (EUR) between two dates (inclusive), highest first. Dates are ISO yyyy-MM-dd. Range at most 400 days. Limit 1 to 10.")]
    public async Task<string> TopCustomers(
        [Description("Start date, yyyy-MM-dd")] string from,
        [Description("End date, yyyy-MM-dd")] string to,
        [Description("How many customers, 1 to 10")] int limit = 5,
        CancellationToken ct = default)
    {
        if (!TryRange(from, to, out var f, out var t, out var error)) return error;
        if (limit is < 1 or > MaxCustomers) return $"Error: limit must be between 1 and {MaxCustomers}.";

        return await RunAsync(nameof(TopCustomers), Arguments(f, t, ("limit", limit.ToString(CultureInfo.InvariantCulture))), async () =>
        {
            var rows = await store.TopCustomersAsync(f, t, limit, ct);
            return rows.Count == 0
                ? $"No sales {f:yyyy-MM-dd} to {t:yyyy-MM-dd}."
                : $"Top customers {f:yyyy-MM-dd} to {t:yyyy-MM-dd}:\n" +
                  string.Join("\n", rows.Select((r, i) => $"{i + 1}. {Escape(r.Customer)}: {Money(r.Amount)} ({r.Orders} orders)"));
        });
    }

    private async Task<string> RunAsync(string tool, string arguments, Func<Task<string>> query)
    {
        try
        {
            var text = await query();
            evidence.RecordCall(tool, arguments, text);
            return $"<tool_result tool=\"{tool}\">\n{text}\n</tool_result>";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "Error: the sales database could not be queried.";
        }
    }

    private static bool TryRange(string from, string to, out DateOnly f, out DateOnly t, out string error)
    {
        t = default;
        error = "";
        if (!TryDate(from, out f)) { error = $"Error: 'from' must be a date in yyyy-MM-dd format, got '{Clip(from)}'."; return false; }
        if (!TryDate(to, out t)) { error = $"Error: 'to' must be a date in yyyy-MM-dd format, got '{Clip(to)}'."; return false; }
        if (f > t) { error = "Error: 'from' must not be after 'to'."; return false; }
        if (t.DayNumber - f.DayNumber > MaxRangeDays) { error = $"Error: the date range may be at most {MaxRangeDays} days."; return false; }
        return true;
    }

    private static bool TryDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static bool TryCatalog(string? value, string[] allowed, string name, out string? canonical, out string error)
    {
        canonical = null;
        error = "";
        if (string.IsNullOrWhiteSpace(value)) return true;
        canonical = allowed.FirstOrDefault(a => a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (canonical is not null) return true;
        error = $"Error: unknown {name} '{Clip(value)}'. Allowed: {string.Join(", ", allowed)}.";
        return false;
    }

    private static string Arguments(DateOnly from, DateOnly to, params (string Name, string? Value)[] extra)
    {
        var sb = new StringBuilder($"from={from:yyyy-MM-dd}, to={to:yyyy-MM-dd}");
        foreach (var (name, value) in extra)
            if (value is not null) sb.Append($", {name}={value}");
        return sb.ToString();
    }

    private static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture) + " EUR";

    private static string Escape(string text) => text.Replace("<", "&lt;");

    private static string Clip(string? value) => Escape(value is { Length: > 40 } ? value[..40] + "..." : value ?? "");
}
