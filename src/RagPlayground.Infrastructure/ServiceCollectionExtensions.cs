using Microsoft.Extensions.AI;
using RagPlayground.Core.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Sales;
using RagPlayground.Infrastructure.Agents;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Infrastructure.Sql;

namespace RagPlayground.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Uygulamanın birbirine bağlandığı tek yer. Her sunum katmanı (bugün CLI, ileride
    /// bir web arayüzü) bunu çağırır ve aynı davranışı elde eder.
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
        var routing = new RoutingOptions(
            configuration.GetSection("Routing:ConfidentialCategories").Get<string[]>() ?? [],
            configuration.GetSection("Routing:ConfidentialSources").Get<string[]>() ?? [],
            configuration.GetValue("Routing:NonEnglishToHosted", true),
            configuration.GetValue("Routing:MultiDocumentSources", 3),
            configuration.GetValue("Routing:MaxLocalContextChars", 6000),
            configuration.GetValue("Routing:StrongMatchScore", 0.60));
        services.AddSingleton(routing);
        services.AddSingleton(new ModelRouter(routing));
        // The hosted model is optional: without an API key (RAG_Gemini__ApiKey) every decision resolves to the local model.
        var geminiKey = configuration["Gemini:ApiKey"];
        var gemini = string.IsNullOrWhiteSpace(geminiKey) ? null : new GeminiOptions(geminiKey, configuration["Gemini:Model"] ?? "gemini-3.1-flash-lite");
        services.AddSingleton(new HostedQuota(configuration.GetValue("Routing:HostedDailyRequestLimit", 200)));
        services.AddSingleton<IChatClient>(sp =>
        {
            var quota = sp.GetRequiredService<HostedQuota>();
            return new ModelRoutingChatClient(
                OllamaClients.CreateChatClient(ollama),
                gemini is null ? null : GeminiClients.CreateChatClient(gemini),
                sp.GetRequiredService<ModelRouter>(),
                sp.GetService<ILogger<ModelRoutingChatClient>>(),
                hostedQuotaAvailable: () => quota.Available,
                onHostedCall: quota.Record);
        });
        services.AddSingleton<IChunkStore>(_ => new SqlServerChunkStore(connectionString, ollama.EmbeddingDimensions));
        services.AddSingleton(sp => new Retriever(
            sp.GetRequiredService<IChunkStore>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            retrieval));
        var sourceWindow = configuration.GetValue("Answering:SourceScoreWindow", 0.10);
        services.AddSingleton(sp => new RagAnswerer(sp.GetRequiredService<Retriever>(), sp.GetRequiredService<IChatClient>(), sourceWindow));
        services.AddSingleton<ISalesStore>(_ => new SqlServerSalesStore(connectionString));
        services.AddSingleton<ISalesSeeder>(_ => new SqlServerSalesSeeder(connectionString));
        // The agent needs the hosted model (ADR-0007): without an API key it is not registered and every question takes the document path.
        if (gemini is not null)
            services.AddSingleton<IQuestionAgent>(sp => new MafQuestionAgent(
                GeminiClients.CreateChatClient(gemini),
                sp.GetRequiredService<Retriever>(),
                sp.GetRequiredService<ModelRouter>(),
                sp.GetRequiredService<ISalesStore>(),
                sp.GetRequiredService<HostedQuota>().Record));
        services.AddSingleton(sp => new QuestionService(
            sp.GetRequiredService<Retriever>(),
            sp.GetRequiredService<ModelRouter>(),
            sp.GetRequiredService<RagAnswerer>(),
            sp.GetService<IQuestionAgent>(),
            () => sp.GetRequiredService<HostedQuota>().Available));
        services.AddSingleton<IQuestionService>(sp => sp.GetRequiredService<QuestionService>());
        services.AddSingleton(sp => new IngestionService(
            sp.GetRequiredService<IChunkStore>(),
            sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>(),
            maxChars, overlapChars,
            [new RagPlayground.Infrastructure.Documents.DocxExtractor(), new RagPlayground.Infrastructure.Documents.PdfExtractor()]));
        return services;
    }
}
