using System.Net.Http.Json;
using System.Text.Json;

namespace RagPlayground.Infrastructure.Ai;

/// <summary>Connection and model settings for a local Ollama server.</summary>
public sealed record OllamaOptions(string BaseUrl, string ChatModel, string EmbeddingModel)
{
    /// <summary>Embedding size the SQL Server column (VECTOR(768)) is declared with.</summary>
    public const int ExpectedEmbeddingDimensions = 768;
}

/// <summary>
/// Startup checks that turn common Ollama misconfigurations into a clear error message
/// instead of a failure deep inside the pipeline.
/// </summary>
public static class OllamaPreflight
{
    public static async Task CheckAsync(OllamaOptions options, HttpClient http, CancellationToken ct)
    {
        var baseUrl = options.BaseUrl.TrimEnd('/');

        var installed = await GetInstalledModelsAsync(baseUrl, http, ct);
        foreach (var model in new[] { options.ChatModel, options.EmbeddingModel })
        {
            if (!installed.Any(name => Matches(name, model)))
                throw new InvalidOperationException(
                    $"Model '{model}' is not installed in Ollama. Run: ollama pull {model}");
        }

        var dimensions = await GetEmbeddingDimensionsAsync(baseUrl, http, options.EmbeddingModel, ct);
        if (dimensions != OllamaOptions.ExpectedEmbeddingDimensions)
            throw new InvalidOperationException(
                $"Embedding model '{options.EmbeddingModel}' returns {dimensions} dimensions, " +
                $"but the database expects {OllamaOptions.ExpectedEmbeddingDimensions}. " +
                "Use a 768-dimension model or change the schema and re-ingest.");
    }

    // "nomic-embed-text" and "nomic-embed-text:latest" are the same model.
    private static bool Matches(string installedName, string wanted) =>
        installedName.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
        (!wanted.Contains(':') && installedName.Equals($"{wanted}:latest", StringComparison.OrdinalIgnoreCase));

    private static async Task<List<string>> GetInstalledModelsAsync(string baseUrl, HttpClient http, CancellationToken ct)
    {
        try
        {
            using var doc = await http.GetFromJsonAsync<JsonDocument>($"{baseUrl}/api/tags", ct)
                ?? throw new InvalidOperationException("Ollama returned an empty response.");
            return doc.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => m.GetProperty("name").GetString() ?? "").ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new InvalidOperationException(
                $"Cannot reach Ollama at {baseUrl}. Is it running? Try: ollama serve", ex);
        }
    }

    private static async Task<int> GetEmbeddingDimensionsAsync(
        string baseUrl, HttpClient http, string model, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(
            $"{baseUrl}/api/embed", new { model, input = "dimension check" }, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return doc.RootElement.GetProperty("embeddings")[0].GetArrayLength();
    }
}
