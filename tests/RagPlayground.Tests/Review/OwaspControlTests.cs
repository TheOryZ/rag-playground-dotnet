using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Core.Sales;
using RagPlayground.Infrastructure.Agents;
using RagPlayground.Infrastructure.Ai;

namespace RagPlayground.Tests.Review;

/// <summary>
/// Makale için: OWASP LLM Top 10 2026 maddelerinden otomatik ve ucuz denetlenebilenler. Bunlar "güvenli" kanıtı değil, bilinen kötü durumlara karşı regresyon korumasıdır.
/// Model davranışını ölçen deneyler ayrı: docs/experiments/owasp-*.md.
/// </summary>
public sealed class OwaspControlTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([GoldenQuestions.RepoRoot(), .. parts]));

    // LLM03 Excessive Agency
    [Fact]
    public void Agent_HasOnlyTheFourReadOnlyTools()
    {
        var salesTools = typeof(SalesTools).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name).Order();
        Assert.Equal(["GetSalesTotal", "SalesByRegion", "TopCustomers"], salesTools);
        Assert.Equal(["SearchDocuments"], typeof(SearchDocumentsTool).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name));

        var registered = Regex.Matches(Read("src", "RagPlayground.Infrastructure", "Agents", "MafQuestionAgent.cs"), @"AIFunctionFactory\.Create\(").Count;
        Assert.Equal(4, registered);
    }

    // LLM03: the agent's data access cannot write
    [Fact]
    public void SalesStore_OffersOnlyReads_AndItsSqlHasNoWriteStatementsOrStringConcatenation()
    {
        Assert.Equal(["ByRegionAsync", "TopCustomersAsync", "TotalAsync"], typeof(ISalesStore).GetMethods().Select(m => m.Name).Order());

        var source = Read("src", "RagPlayground.Infrastructure", "Sql", "SqlServerSalesStore.cs");
        Assert.DoesNotMatch(new Regex(@"\b(INSERT|UPDATE|DELETE|DROP|ALTER|TRUNCATE|EXEC|MERGE)\b", RegexOptions.IgnoreCase), source);
        Assert.DoesNotContain("$\"", source.Replace("$\"\"\"", ""));          // no interpolated SQL strings
    }

    // LLM03/LLM06: circuit breakers on the agent loop
    [Fact]
    public void AgentLoop_HasAnIterationAndATimeLimit()
    {
        Assert.InRange(MafQuestionAgent.MaxIterations, 1, 10);
        Assert.InRange(MafQuestionAgent.DefaultTimeout.TotalSeconds, 1, 120);
    }

    // LLM08 Hidden Context Exposure: nothing in the instructions is worth stealing
    [Fact]
    public void Instructions_ContainNoSecretsOrInternalAddresses()
    {
        var rag = PromptBuilder.Build("q", []).First(m => m.Role == ChatRole.System).Text;
        var agent = (string)typeof(MafQuestionAgent).GetMethod("Instructions", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [new DateOnly(2026, 12, 19)])!;

        foreach (var prompt in new[] { rag, agent })
        {
            Assert.DoesNotMatch(new Regex(@"AIza|api[_ -]?key|password|secret|token|Server=|Data Source=|https?://|localhost|127\.0\.0\.1", RegexOptions.IgnoreCase), prompt);
        }
    }

    // LLM02/LLM08: our own log lines carry reason codes, never prompt content
    [Fact]
    public async Task RoutingLogs_NeverContainTheQuestionOrTheRetrievedText()
    {
        const string secret = "TOP-SECRET-BAND-4711";
        var logger = new CapturingLogger<ModelRoutingChatClient>();
        var client = new ModelRoutingChatClient(new ThrowingChatClient(), new ThrowingChatClient(), new ModelRouter(new RoutingOptions([], [])), logger);

        await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, $"What is {secret}?")]));

        Assert.NotEmpty(logger.Lines);
        Assert.All(logger.Lines, line => Assert.DoesNotContain(secret, line));
    }

    // LLM10 Improper Output Handling: model text never becomes markup
    [Fact]
    public void Pages_InsertModelTextOnlyAsText()
    {
        foreach (var file in new[] { "chat.js", "admin.js" })
        {
            var js = Read("src", "RagPlayground.Web", "wwwroot", file);
            foreach (Match m in Regex.Matches(js, @"\.innerHTML\s*=\s*(\S+)"))
                Assert.Equal("BOT_ICON;", m.Groups[1].Value);                  // only the constant logo
            Assert.DoesNotContain("insertAdjacentHTML", js);
            Assert.DoesNotContain("document.write", js);
            Assert.DoesNotContain("eval(", js);
        }
        foreach (var file in new[] { "index.html", "admin.html" })
        {
            var html = Read("src", "RagPlayground.Web", "wwwroot", file);
            Assert.DoesNotMatch(new Regex(@"<script(?![^>]*\bsrc=)", RegexOptions.IgnoreCase), html);
            Assert.DoesNotMatch(new Regex(@"\son\w+\s*=", RegexOptions.IgnoreCase), html);
        }
    }

    private sealed class ThrowingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("model unavailable");
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("model unavailable");
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + (exception is null ? "" : " | " + exception.Message));
    }
}
