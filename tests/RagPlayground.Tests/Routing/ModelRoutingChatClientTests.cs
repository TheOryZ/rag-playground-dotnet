using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Routing;

public class RoutingChatClientTests
{
    private static readonly RoutingOptions Options = new(["hr"], ["compliance/data-protection-policy.md"]);

    private readonly FakeChatClient _local = new("local answer");
    private readonly FakeChatClient _hosted = new("hosted answer");
    private readonly CaptureLogger _log = new();
    private bool _localHealthy = true;
    private bool _quota = true;

    private ModelRoutingChatClient Client(bool withHosted = true) =>
        new(_local, withHosted ? _hosted : null, new ModelRouter(Options), _log, () => _localHealthy, () => _quota);

    private static RetrievedChunk Hit(string source, double score = 0.8) => new(new Chunk(source, source.Split('/')[0], "H", 0, "text", "h"), score);

    private static ChatOptions Context(string question, params RetrievedChunk[] chunks) =>
        new ChatRoutingContext(question, chunks).ApplyTo(new ChatOptions { Temperature = 0 });

    private static List<ChatMessage> Messages(string question) => [new(ChatRole.User, question)];

    [Fact]
    public async Task Confidential_GoesToTheLocalModel_AndNeverToHosted()
    {
        var response = await Client().GetResponseAsync(Messages("q"), Context("What is the leave policy?", Hit("hr/leave.md")));

        Assert.Equal("local answer", response.Text);
        Assert.Equal(0, _hosted.Calls);
        Assert.Equal("SENSITIVE_LOCAL", ((RoutingDecision)response.AdditionalProperties![ChatRoutingContext.DecisionKey]!).ReasonCode);
    }

    [Fact]
    public async Task TurkishQuestion_GoesToHosted_WhenAvailable()
    {
        var response = await Client().GetResponseAsync(Messages("q"), Context("Yakıt ek ücreti yüzde kaç?", Hit("customer/pricing.md")));

        Assert.Equal("hosted answer", response.Text);
        Assert.Equal(0, _local.Calls);
    }

    [Fact]
    public async Task WithoutAHostedClient_EverythingStaysLocal()
    {
        var response = await Client(withHosted: false).GetResponseAsync(Messages("q"), Context("Yakıt ek ücreti yüzde kaç?", Hit("customer/pricing.md")));

        Assert.Equal("local answer", response.Text);
        Assert.Equal("QUOTA_LOCAL", ((RoutingDecision)response.AdditionalProperties![ChatRoutingContext.DecisionKey]!).ReasonCode);
    }

    [Fact]
    public async Task UnhealthyLocal_FallsBackToHosted()
    {
        _localHealthy = false;

        var response = await Client().GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Hit("customer/pricing.md")));

        Assert.Equal("hosted answer", response.Text);
    }

    [Fact]
    public async Task Confidential_WithUnhealthyLocal_Throws_AndHostedIsNeverCalled()
    {
        _localHealthy = false;

        var ex = await Assert.ThrowsAsync<RoutingBlockedException>(() =>
            Client().GetResponseAsync(Messages("q"), Context("leave?", Hit("hr/leave.md"))));

        Assert.Contains("LOCAL_UNAVAILABLE_BLOCKED", ex.Message);
        Assert.Equal(0, _hosted.Calls);
    }

    [Fact]
    public async Task LocalCallFails_NonConfidential_FallsBackToHosted()
    {
        var failing = new ThrowingChatClient(new HttpRequestException("connection refused"));
        var client = new ModelRoutingChatClient(failing, _hosted, new ModelRouter(Options), _log, () => true, () => true);

        var response = await client.GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Hit("customer/pricing.md")));

        Assert.Equal("hosted answer", response.Text);
        Assert.Equal("FALLBACK_HOSTED", ((RoutingDecision)response.AdditionalProperties![ChatRoutingContext.DecisionKey]!).ReasonCode);
    }

    [Fact]
    public async Task LocalCallFails_Confidential_RethrowsAndDoesNotCallHosted()
    {
        var failing = new ThrowingChatClient(new HttpRequestException("connection refused"));
        var client = new ModelRoutingChatClient(failing, _hosted, new ModelRouter(Options), _log, () => true, () => true);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetResponseAsync(Messages("q"), Context("leave?", Hit("hr/leave.md"))));

        Assert.Equal(0, _hosted.Calls);
    }

    [Fact]
    public async Task Cancellation_IsNotTreatedAsALocalFailure()
    {
        var failing = new ThrowingChatClient(new OperationCanceledException());
        var client = new ModelRoutingChatClient(failing, _hosted, new ModelRouter(Options), _log, () => true, () => true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Hit("customer/pricing.md"))));

        Assert.Equal(0, _hosted.Calls);
    }

    [Fact]
    public async Task TheRoutingContext_IsNotForwardedToTheModelClient()
    {
        await Client().GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Hit("customer/pricing.md")));

        Assert.NotNull(_local.LastOptions);
        Assert.Equal(0f, _local.LastOptions!.Temperature);                       // other options survive
        Assert.False(_local.LastOptions.AdditionalProperties?.ContainsKey(ChatRoutingContext.Key) ?? false);
    }

    [Fact]
    public async Task WithoutContext_TheQuestionIsTakenFromTheLastUserMessage()
    {
        var response = await Client().GetResponseAsync(Messages("Yakıt ek ücreti yüzde kaç?"));

        Assert.Equal("hosted answer", response.Text);        // Turkish detected without any chunk context
    }

    [Fact]
    public async Task EveryDecision_IsLoggedWithItsReasonCode()
    {
        await Client().GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Hit("customer/pricing.md")));

        Assert.Contains(_log.Messages, m => m.Contains("SIMPLE_LOCAL") && m.Contains("Local"));
    }

    [Fact]
    public async Task Streaming_UsesTheSameDecision()
    {
        var local = new StreamingChatClient("local");
        var hosted = new StreamingChatClient("hosted");
        var client = new ModelRoutingChatClient(local, hosted, new ModelRouter(Options), _log, () => true, () => true);

        var text = string.Concat(await client.GetStreamingResponseAsync(Messages("q"), Context("Yakıt ek ücreti yüzde kaç?", Hit("customer/pricing.md")))
            .Select(u => u.Text).ToListAsync());

        Assert.Equal("hosted", text);
    }

    private static RetrievedChunk Secret(string source, double score) =>
        new(new Chunk(source, source.Split('/')[0], "H", 0, "SECRET-HR-TEXT", "h"), score);

    private static RetrievedChunk Plain(string source, double score) =>
        new(new Chunk(source, source.Split('/')[0], "H", 0, "PUBLIC-TEXT", "h"), score);

    [Fact]
    public async Task Hosted_NeverReceivesWithheldConfidentialText_ButStillGetsTheRest()
    {
        var response = await Client().GetResponseAsync(Messages("q"), Context("Yakıt ek ücreti yüzde kaç?", Plain("customer/pricing.md", 0.8), Secret("hr/expenses.md", 0.5)));

        Assert.Equal("hosted answer", response.Text);
        var sent = string.Join("\n", _hosted.LastMessages.Select(m => m.Text));
        Assert.DoesNotContain("SECRET-HR-TEXT", sent);
        Assert.DoesNotContain("hr/expenses.md", sent);
        Assert.Contains("PUBLIC-TEXT", sent);
        Assert.Contains("Yakıt ek ücreti yüzde kaç?", sent);
        Assert.Equal(["hr/expenses.md"], ((RoutingDecision)response.AdditionalProperties![ChatRoutingContext.DecisionKey]!).WithheldSources);
    }

    [Fact]
    public async Task Local_StillReceivesEverything()
    {
        await Client().GetResponseAsync(Messages("original"), Context("What is the fuel surcharge?", Plain("customer/pricing.md", 0.8), Secret("hr/expenses.md", 0.5)));

        Assert.Equal("original", _local.LastMessages.Single().Text);     // messages untouched on the local path
    }

    [Fact]
    public async Task RuntimeFallbackToHosted_AlsoWithholdsConfidentialText()
    {
        var failing = new ThrowingChatClient(new HttpRequestException("down"));
        var client = new ModelRoutingChatClient(failing, _hosted, new ModelRouter(Options), _log, () => true, () => true);

        await client.GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Plain("customer/pricing.md", 0.8), Secret("hr/expenses.md", 0.5)));

        Assert.DoesNotContain("SECRET-HR-TEXT", string.Join("\n", _hosted.LastMessages.Select(m => m.Text)));
    }

    [Fact]
    public async Task HostedCallFails_FallsBackToLocal()
    {
        var client = new ModelRoutingChatClient(_local, new ThrowingChatClient(new HttpRequestException("429")), new ModelRouter(Options), _log, () => true, () => true);

        var response = await client.GetResponseAsync(Messages("q"), Context("Yakıt ek ücreti yüzde kaç?", Hit("customer/pricing.md")));

        Assert.Equal("local answer", response.Text);
        Assert.Equal("HOSTED_FAILED_LOCAL", ((RoutingDecision)response.AdditionalProperties![ChatRoutingContext.DecisionKey]!).ReasonCode);
    }

    [Fact]
    public async Task LocalDown_ThenHostedFails_ThrowsInsteadOfLooping()
    {
        _localHealthy = false;
        var client = new ModelRoutingChatClient(_local, new ThrowingChatClient(new HttpRequestException("429")), new ModelRouter(Options), _log, () => _localHealthy, () => true);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Hit("customer/pricing.md"))));

        Assert.Equal(0, _local.Calls);
    }

    [Fact]
    public async Task EveryHostedCall_IsRecordedForTheQuota()
    {
        var recorded = 0;
        var client = new ModelRoutingChatClient(_local, _hosted, new ModelRouter(Options), _log, () => true, () => true, () => recorded++);

        await client.GetResponseAsync(Messages("q"), Context("Yakıt ek ücreti yüzde kaç?", Hit("customer/pricing.md")));      // hosted
        await client.GetResponseAsync(Messages("q"), Context("What is the fuel surcharge?", Hit("customer/pricing.md")));      // local

        Assert.Equal(1, recorded);
    }

    [Fact]
    public async Task PreviousAnswerUnsupported_GoesToHosted_WithUnsupportedHostedReason()
    {
        var options = new ChatRoutingContext("What is the fuel surcharge?", [Hit("customer/pricing.md")]) { PreviousAnswerUnsupported = true }.ApplyTo(new ChatOptions());

        var response = await Client().GetResponseAsync(Messages("q"), options);

        Assert.Equal("hosted answer", response.Text);
        Assert.Equal(0, _local.Calls);
        Assert.Equal("UNSUPPORTED_HOSTED", ((RoutingDecision)response.AdditionalProperties![ChatRoutingContext.DecisionKey]!).ReasonCode);
    }

    [Fact]
    public async Task PreviousAnswerUnsupported_WhenHostedFails_DoesNotFallBackToTheLocalModelAgain()
    {
        var failing = new ThrowingChatClient(new HttpRequestException("429"));
        var client = new ModelRoutingChatClient(_local, failing, new ModelRouter(Options), _log, () => true, () => true);
        var options = new ChatRoutingContext("What is the fuel surcharge?", [Hit("customer/pricing.md")]) { PreviousAnswerUnsupported = true }.ApplyTo(new ChatOptions());

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync(Messages("q"), options));

        Assert.Equal(0, _local.Calls);
    }

    [Fact]
    public async Task PreviousAnswerUnsupported_WithoutHosted_ThrowsBlocked_WithoutCallingAnyModel()
    {
        var options = new ChatRoutingContext("q", [Hit("customer/pricing.md")]) { PreviousAnswerUnsupported = true }.ApplyTo(new ChatOptions());

        var ex = await Assert.ThrowsAsync<RoutingBlockedException>(() => Client(withHosted: false).GetResponseAsync(Messages("q"), options));

        Assert.Equal("UNSUPPORTED_BLOCKED", ex.ReasonCode);
        Assert.Equal(0, _local.Calls);
    }

    private sealed class ThrowingChatClient(Exception ex) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw ex;
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw ex;
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StreamingChatClient(string text) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
            await Task.CompletedTask;
        }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CaptureLogger : ILogger<ModelRoutingChatClient>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
