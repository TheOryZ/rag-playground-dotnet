using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RagPlayground.Cli;
using RagPlayground.Infrastructure;
using RagPlayground.Infrastructure.Ai;

// Composition root: read settings, register services, run the command.
// Environment variables override appsettings.json, for example RAG_Database__ConnectionString.
var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddEnvironmentVariables(prefix: "RAG_")
    .Build();

using var services = new ServiceCollection().AddRagPlayground(configuration).BuildServiceProvider();

try
{
    // Fail early, with a readable message, when Ollama or its models are not ready.
    if (args.Length > 0 && args[0].ToLowerInvariant() is "ingest" or "ask")
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        await OllamaPreflight.CheckAsync(services.GetRequiredService<OllamaOptions>(), http, CancellationToken.None);
    }
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

return await CliApp.RunAsync(args, Console.In, Console.Out, Console.Error, services, CancellationToken.None);
