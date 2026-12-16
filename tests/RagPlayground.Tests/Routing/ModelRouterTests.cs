using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;

namespace RagPlayground.Tests.Routing;

public class ModelRouterTests
{
    private static readonly RoutingOptions Options = new(
        ConfidentialCategories: ["hr"],
        ConfidentialSources: ["compliance/data-protection-policy.md"]);

    private readonly ModelRouter _router = new(Options);

    private static RetrievedChunk Hit(string source, double score, string content = "text", string? category = null) =>
        new(new Chunk(source, category ?? source.Split('/')[0], "H", 0, content, "h"), score);

    private static RoutingRequest Request(string question = "What is the fuel surcharge?", RetrievedChunk[]? chunks = null,
        bool batch = false, bool localHealthy = true, bool quota = true) =>
        new(question, chunks ?? [Hit("customer/pricing.md", 0.80)], batch, localHealthy, quota);

    // ---- rule 1: sensitivity
    [Fact]
    public void Confidential_Category_RoutesLocal()
    {
        var d = _router.Decide(Request(chunks: [Hit("hr/leave.md", 0.9)]));

        Assert.Equal(new RoutingDecision(ModelTarget.Local, "SENSITIVE_LOCAL"), d);
    }

    [Fact]
    public void Confidential_Source_RoutesLocal_EvenWhenItsCategoryIsNotConfidential()
    {
        var d = _router.Decide(Request(chunks: [Hit("compliance/data-protection-policy.md", 0.9)]));

        Assert.Equal("SENSITIVE_LOCAL", d.ReasonCode);
        Assert.Equal(ModelTarget.Local, d.Target);
    }

    [Fact]
    public void Confidential_OneConfidentialChunkAmongMany_StillRoutesLocal() =>
        Assert.Equal("SENSITIVE_LOCAL", _router.Decide(Request(chunks:
            [Hit("customer/a.md", 0.9), Hit("operations/b.md", 0.8), Hit("hr/c.md", 0.7)])).ReasonCode);

    [Fact]
    public void Confidential_Matching_IgnoresCaseAndBackslashes() =>
        Assert.Equal("SENSITIVE_LOCAL", _router.Decide(Request(chunks: [Hit(@"Compliance\Data-Protection-Policy.md", 0.9, category: "HR")])).ReasonCode);

    [Fact]
    public void Confidential_Wins_OverTurkishQuestionAndComplexity() =>
        Assert.Equal("SENSITIVE_LOCAL", _router.Decide(Request("Yıllık izin kaç gün?",
            [Hit("hr/a.md", 0.9), Hit("x/b.md", 0.8), Hit("y/c.md", 0.7)])).ReasonCode);

    [Fact]
    public void Confidential_LocalUnhealthy_IsBlocked_NeverSentToHosted()
    {
        var d = _router.Decide(Request(chunks: [Hit("hr/leave.md", 0.9)], localHealthy: false, quota: true));

        Assert.True(d.Blocked);
        Assert.Equal("LOCAL_UNAVAILABLE_BLOCKED", d.ReasonCode);
        Assert.Equal(ModelTarget.Local, d.Target);
    }

    // ---- rule 3: provider health and quota
    [Fact]
    public void LocalDown_FallsBackToHosted() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "FALLBACK_HOSTED"), _router.Decide(Request(localHealthy: false)));

    [Fact]
    public void LocalDown_AndHostedOutOfQuota_IsBlocked()
    {
        var d = _router.Decide(Request(localHealthy: false, quota: false));

        Assert.True(d.Blocked);
        Assert.Equal("NO_PROVIDER_AVAILABLE", d.ReasonCode);
    }

    [Fact]
    public void HostedQuotaExhausted_UsesLocal_EvenForTurkishOrComplexQuestions() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Local, "QUOTA_LOCAL"),
            _router.Decide(Request("Yakıt ek ücreti yüzde kaç?", [Hit("a/1.md", 0.5), Hit("b/2.md", 0.5), Hit("c/3.md", 0.5)], quota: false)));

    // ---- rule 4: batch
    [Fact]
    public void Batch_UsesLocal_EvenForTurkish() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Local, "BATCH_LOCAL"), _router.Decide(Request("Yakıt ek ücreti yüzde kaç?", batch: true)));

    // ---- rule 5: language
    [Fact]
    public void TurkishQuestion_UsesHosted() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "LANGUAGE_HOSTED"), _router.Decide(Request("Yakıt ek ücreti yüzde kaç?")));

    [Fact]
    public void TurkishQuestion_StaysLocal_WhenTheRuleIsSwitchedOff()
    {
        var router = new ModelRouter(Options with { NonEnglishToHosted = false });

        Assert.Equal("SIMPLE_LOCAL", router.Decide(Request("Yakıt ek ücreti yüzde kaç?")).ReasonCode);
    }

    // ---- rule 6: complexity
    [Fact]
    public void SingleStrongMatch_UsesLocal() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Local, "SIMPLE_LOCAL"), _router.Decide(Request()));

    [Fact]
    public void ThreeDistinctSources_IsMultiDocumentSynthesis_UsesHosted() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "COMPLEX_HOSTED"),
            _router.Decide(Request(chunks: [Hit("a/1.md", 0.9), Hit("b/2.md", 0.8), Hit("c/3.md", 0.7)])));

    [Fact]
    public void ManyChunksOfTheSameSource_AreStillASingleDocument() =>
        Assert.Equal("SIMPLE_LOCAL", _router.Decide(Request(chunks: [Hit("a/1.md", 0.9), Hit("a/1.md", 0.8), Hit("a/1.md", 0.7)])).ReasonCode);

    [Fact]
    public void LongContext_UsesHosted() =>
        Assert.Equal("COMPLEX_HOSTED", _router.Decide(Request(chunks: [Hit("a/1.md", 0.9, new string('x', 6001))])).ReasonCode);

    [Fact]
    public void WeakBestMatch_UsesHosted() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "WEAK_MATCH_HOSTED"), _router.Decide(Request(chunks: [Hit("a/1.md", 0.55)])));

    [Fact]
    public void NoChunks_UsesLocal_BecauseNoModelCallIsNeeded() =>
        Assert.Equal("NO_CONTEXT_LOCAL", _router.Decide(Request(chunks: [])).ReasonCode);

    // ---- options
    [Fact]
    public void Options_AreValidated()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelRouter(Options with { MultiDocumentSources = 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelRouter(Options with { MaxLocalContextChars = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModelRouter(Options with { StrongMatchScore = 1.5 }));
    }
}
