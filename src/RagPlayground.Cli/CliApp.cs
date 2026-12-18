using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Sales;

namespace RagPlayground.Cli;

/// <summary>
/// Komut satırı "sunum katmanı": argümanları okur, Core servislerini çağırır, sonuçları yazdırır.
/// İş mantığı içermez; böylece bir web arayüzü ileride aynı servisleri yeniden kullanabilir (bkz. AddRagPlayground).
/// </summary>
public static class CliApp
{
    public const string DefaultDataFolder = "data/kestrel-haul";

    private const string Usage = """
        Usage:
          ingest [folder] [--skip-unreadable]
                               Load documents (.md, .docx, .pdf with a text layer) into the database (default: data/kestrel-haul).
                               A file that cannot be read (for example a scanned PDF) stops the load, unless --skip-unreadable
                               is given: then it is skipped and listed.
          seed-sales           Create and fill the synthetic sales tables (safe to repeat; replaces the sales rows)
          ask "<question>"     Answer a question from the documents and, with a Gemini key, from the sales data (the tools used are shown)
          ask                  Interactive mode: type questions, finish with an empty line
        """;

    /// <returns>0 başarılı, 1 beklenen hata (mesaj yazdırıldı), 2 hatalı kullanım.</returns>
    public static async Task<int> RunAsync(
        string[] args, TextReader input, TextWriter output, TextWriter error, IServiceProvider services, CancellationToken ct)
    {
        if (args.Length == 0)
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "ingest" => await IngestAsync(args.Skip(1).ToArray(), output, error, services, ct),
                "seed-sales" => await SeedSalesAsync(args.Skip(1).ToArray(), output, error, services, ct),
                "ask" => await AskAsync(args.Skip(1).ToArray(), input, output, services, ct),
                _ => Unknown(args[0], error)
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or DirectoryNotFoundException or SqlException or HttpRequestException)
        {
            error.WriteLine($"Error: {ex.Message.ReplaceLineEndings(" ")}");
            return 1;
        }
    }

    private static int Unknown(string command, TextWriter error)
    {
        error.WriteLine($"Unknown command '{command}'.");
        error.WriteLine(Usage);
        return 2;
    }

    private const string SkipUnreadableOption = "--skip-unreadable";

    private static async Task<int> IngestAsync(string[] args, TextWriter output, TextWriter error, IServiceProvider services, CancellationToken ct)
    {
        var unknown = args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal) && a != SkipUnreadableOption);
        if (unknown is not null)
        {
            error.WriteLine($"Unknown option '{unknown}'. Supported: {SkipUnreadableOption}.");
            error.WriteLine(Usage);
            return 2;
        }
        var skipUnreadable = args.Contains(SkipUnreadableOption);
        var folder = args.FirstOrDefault(a => a != SkipUnreadableOption) ?? DefaultDataFolder;

        var skipped = new List<(string Path, string Reason)>();
        var watch = Stopwatch.StartNew();
        await services.GetRequiredService<Core.Retrieval.IChunkStore>().EnsureSchemaAsync(ct);
        var result = await services.GetRequiredService<IngestionService>().IngestAsync(
            folder, ct, skipUnreadable ? (path, reason) => skipped.Add((path, reason)) : null);
        output.WriteLine($"Ingested {result.Documents} documents, {result.Chunks} chunks ({result.Skipped} unchanged) in {watch.Elapsed.TotalSeconds:F1}s.");
        if (skipped.Count > 0)
        {
            output.WriteLine($"Skipped {skipped.Count} unreadable file(s):");
            foreach (var (path, reason) in skipped) output.WriteLine($"  - {path}: {reason.ReplaceLineEndings(" ")}");
        }
        return 0;
    }

    private static async Task<int> SeedSalesAsync(string[] args, TextWriter output, TextWriter error, IServiceProvider services, CancellationToken ct)
    {
        if (args.Length > 0)
        {
            error.WriteLine($"'seed-sales' takes no arguments, got '{args[0]}'.");
            error.WriteLine(Usage);
            return 2;
        }
        var (orders, customers) = await services.GetRequiredService<ISalesSeeder>().SeedAsync(ct);
        output.WriteLine($"Seeded {orders} orders, {customers} customers.");
        return 0;
    }

    private static async Task<int> AskAsync(
        string[] words, TextReader input, TextWriter output, IServiceProvider services, CancellationToken ct)
    {
        var answerer = services.GetRequiredService<QuestionService>();

        if (words.Length > 0)
        {
            Print(await answerer.AskAsync(string.Join(' ', words), ct), output);
            return 0;
        }

        while (await input.ReadLineAsync(ct) is { } line && !string.IsNullOrWhiteSpace(line))
            Print(await answerer.AskAsync(line, ct), output);
        return 0;
    }

    private static void Print(Answer answer, TextWriter output)
    {
        output.WriteLine(answer.Text);
        if (answer.ToolLines is { Count: > 0 })
            foreach (var line in answer.ToolLines) output.WriteLine(line);
        if (answer.Sources.Count > 0)
        {
            output.WriteLine(Messages.For(answer.Language).SourcesLabel);
            foreach (var source in answer.Sources) output.WriteLine($"  - {source}");
        }
        if (answer.Route is { } route)
        {
            var withheld = route.WithheldSources.Count == 0 ? "" : $", {route.WithheldSources.Count} confidential document{(route.WithheldSources.Count == 1 ? "" : "s")} withheld";
            output.WriteLine($"[{route.Target.ToString().ToLowerInvariant()}: {route.ReasonCode}{withheld}]");
        }
        output.WriteLine();
    }
}
