using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;

namespace RagPlayground.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// The single place where the application is wired together. Every presentation layer (CLI today,
    /// a web UI later) calls this and gets identical behaviour.
    /// </summary>
    public static IServiceCollection AddRagPlayground(this IServiceCollection services, IConfiguration configuration)
    {
        var ollama = new OllamaOptions(
            configuration["Ollama:BaseUrl"] ?? "http://127.0.0.1:11434",
            configuration["Ollama:ChatModel"] ?? "llama3.2:3b",
            configuration["Ollama:EmbeddingModel"] ?? "bge-m3",
            configuration.GetValue("Ollama:EmbeddingDimensions", 1024));
        var connectionString = configuration["Database:ConnectionString"]
            ?? throw new InvalidOperationException("Database:ConnectionString is not configured.");
        var retrieval = new RetrievalOptions(
            configuration.GetValue("Retrieval:TopK", 4),
            configuration.GetValue("Retrieval:MinScore", 0.45));
        var maxChars = configuration.GetValue("Chunking:MaxChars", 800);
        var overlapChars = configuration.GetValue("Chunking:OverlapChars", 100);

        services.AddSingleton(ollama);
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(_ => OllamaClients.CreateEmbeddingGenerator(ollama));
        services.AddSingleton<IChatClient>(_ => OllamaClients.CreateChatClient(ollama));
        services.AddSingleton<IChunkStore>(_ => new SqlServerChunkStore(connectionString, ollama.EmbeddingDimensions));
        services.AddSingleton(sp => new Retriever(
            sp.GetRequiredService<IChunkStore>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            retrieval));
        var sourceWindow = configuration.GetValue("Answering:SourceScoreWindow", 0.10);
        services.AddSingleton(sp => new RagAnswerer(sp.GetRequiredService<Retriever>(), sp.GetRequiredService<IChatClient>(), sourceWindow));
        services.AddSingleton(sp => new IngestionService(
            sp.GetRequiredService<IChunkStore>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            maxChars, overlapChars));
        return services;
    }
}
