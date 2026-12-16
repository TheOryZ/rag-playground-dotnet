using Microsoft.Extensions.AI;
using OllamaSharp;

namespace RagPlayground.Infrastructure.Ai;

/// <summary>
/// Ollama destekli MEAI istemcilerini oluşturur. Uygulamanın geri kalanı yalnızca
/// <see cref="IEmbeddingGenerator{TInput,TEmbedding}"/> ve <see cref="IChatClient"/> arayüzlerini görür (ADR-0001).
/// </summary>
public static class OllamaClients
{
    public static IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(OllamaOptions options, HttpClient? http = null) =>
        Create(options, options.EmbeddingModel, http);

    public static IChatClient CreateChatClient(OllamaOptions options, HttpClient? http = null) =>
        Create(options, options.ChatModel, http);

    // OllamaApiClient implements both MEAI interfaces; the model name decides what it is used for.
    private static OllamaApiClient Create(OllamaOptions options, string model, HttpClient? http)
    {
        http ??= new HttpClient { BaseAddress = new Uri(options.BaseUrl), Timeout = TimeSpan.FromMinutes(2) };
        http.BaseAddress ??= new Uri(options.BaseUrl);
        return new OllamaApiClient(http, model);
    }
}
