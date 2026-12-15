using RagPlayground.Infrastructure.Ai;

// Temporary entry point: verifies the local Ollama setup. Replaced by the real CLI in Task 6.
// Note: use 127.0.0.1, not "localhost". On Windows "localhost" can resolve to IPv6 (::1)
// first, while Ollama listens on IPv4 only.
var baseUrl = args.Length > 0 ? args[0] : "http://127.0.0.1:11434";
var chatModel = args.Length > 1 ? args[1] : "llama3.2:3b";
var options = new OllamaOptions(baseUrl, chatModel, "nomic-embed-text");
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
try
{
    await OllamaPreflight.CheckAsync(options, http, CancellationToken.None);
    Console.WriteLine("Ollama preflight OK.");
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
return 0;
