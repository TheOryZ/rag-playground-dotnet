using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;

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
          ingest [folder]      Load documents (.md, .docx, .pdf with a text layer) into the database (default: data/kestrel-haul)
          ask "<question>"     Answer a question from the documents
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
                "ingest" => await IngestAsync(args.ElementAtOrDefault(1) ?? DefaultDataFolder, output, services, ct),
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

    private static async Task<int> IngestAsync(string folder, TextWriter output, IServiceProvider services, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        await services.GetRequiredService<Core.Retrieval.IChunkStore>().EnsureSchemaAsync(ct);
        var result = await services.GetRequiredService<IngestionService>().IngestAsync(folder, ct);
        output.WriteLine($"Ingested {result.Documents} documents, {result.Chunks} chunks ({result.Skipped} unchanged) in {watch.Elapsed.TotalSeconds:F1}s.");
        return 0;
    }

    private static async Task<int> AskAsync(
        string[] words, TextReader input, TextWriter output, IServiceProvider services, CancellationToken ct)
    {
        var answerer = services.GetRequiredService<RagAnswerer>();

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
