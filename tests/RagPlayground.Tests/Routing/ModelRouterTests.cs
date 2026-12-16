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
    public void Confidential_TopChunk_EvenAmongMany_RoutesLocal() =>
        Assert.Equal("SENSITIVE_LOCAL", _router.Decide(Request(chunks:
            [Hit("hr/c.md", 0.9), Hit("customer/a.md", 0.8), Hit("operations/b.md", 0.7)])).ReasonCode);

    [Fact]
    public void Confidential_TiedWithTheBestChunk_IsTreatedAsConfidential() =>
        Assert.Equal("SENSITIVE_LOCAL", _router.Decide(Request(chunks: [Hit("customer/a.md", 0.8), Hit("hr/c.md", 0.8)])).ReasonCode);

    // ---- option B: confidential chunks that are only trailing distractors are withheld from the hosted model
    [Fact]
    public void ConfidentialBelowTheBest_TurkishQuestion_GoesHosted_AndTheConfidentialSourceIsWithheld()
    {
        var d = _router.Decide(Request("Yakıt ek ücreti yüzde kaç?", [Hit("customer/pricing.md", 0.8), Hit("hr/expenses.md", 0.5)]));

        Assert.Equal(ModelTarget.Hosted, d.Target);
        Assert.Equal("LANGUAGE_HOSTED", d.ReasonCode);
        Assert.Equal(["hr/expenses.md"], d.WithheldSources);
    }

    [Fact]
    public void ConfidentialBelowTheBest_SimpleQuestion_StaysLocal_AndNothingIsWithheld()
    {
        var d = _router.Decide(Request(chunks: [Hit("customer/pricing.md", 0.8), Hit("hr/expenses.md", 0.5)]));

        Assert.Equal(new RoutingDecision(ModelTarget.Local, "SIMPLE_LOCAL"), d);   // local sees everything
        Assert.Empty(d.WithheldSources);
    }

    [Fact]
    public void ConfidentialBelowTheBest_LocalDown_FallsBackToHosted_WithTheSourceWithheld()
    {
        var d = _router.Decide(Request(chunks: [Hit("customer/pricing.md", 0.8), Hit("hr/expenses.md", 0.5)], localHealthy: false));

        Assert.Equal("FALLBACK_HOSTED", d.ReasonCode);
        Assert.Equal(["hr/expenses.md"], d.WithheldSources);
    }

    [Fact]
    public void Complexity_IsJudgedOnTheChunksTheHostedModelWouldSee() =>
        Assert.Equal("SIMPLE_LOCAL", _router.Decide(Request(chunks:
            [Hit("a/1.md", 0.9), Hit("b/2.md", 0.8), Hit("hr/3.md", 0.7)])).ReasonCode);   // hr/3 is withheld, so only 2 documents count

    [Fact]
    public void ForHosted_SplitsConfidentialFromVisibleChunks()
    {
        var (kept, withheld) = _router.ForHosted([Hit("a/1.md", 0.9), Hit("hr/2.md", 0.8), Hit("hr/2.md", 0.7), Hit("b/3.md", 0.6)]);

        Assert.Equal(["a/1.md", "b/3.md"], kept.Select(c => c.Chunk.SourcePath));
        Assert.Equal(["hr/2.md"], withheld);
    }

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

    // ---- the confidentiality marker on the chunk itself (set from the document's front matter)
    [Fact]
    public void ChunkMarkedConfidential_RoutesLocal_EvenInAnOrdinaryCategoryAndSource() =>
        Assert.Equal("SENSITIVE_LOCAL", _router.Decide(Request(chunks:
            [new RetrievedChunk(new Chunk("operations/payroll.md", "operations", "H", 0, "t", "h", Confidential: true), 0.9)])).ReasonCode);

    [Fact]
    public void ChunkMarkedConfidential_BelowTheBest_IsWithheldFromHosted() =>
        Assert.Equal(["operations/payroll.md"], _router.Decide(Request("Yakıt ek ücreti yüzde kaç?",
            [Hit("customer/pricing.md", 0.8), new RetrievedChunk(new Chunk("operations/payroll.md", "operations", "H", 0, "t", "h", Confidential: true), 0.5)])).WithheldSources);

    [Fact]
    public void ForHosted_UsesTheChunkMarker() =>
        Assert.Equal(["operations/payroll.md"],
            _router.ForHosted([new RetrievedChunk(new Chunk("operations/payroll.md", "operations", "H", 0, "t", "h", Confidential: true), 0.5)]).Withheld);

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

    // ---- rule 7: quality escalation (ADR-0006)
    private static RoutingRequest Retry(RetrievedChunk[]? chunks = null, bool quota = true) =>
        Request(chunks: chunks, quota: quota) with { PreviousAnswerUnsupported = true };

    [Fact]
    public void AnUnsupportedLocalAnswer_IsRetriedOnHosted_WhenHostedIsAvailable() =>
        Assert.Equal(new RoutingDecision(ModelTarget.Hosted, "UNSUPPORTED_HOSTED"), _router.Decide(Retry()));

    [Fact]
    public void TheRetry_IgnoresLanguageAndComplexityRules_AndGoesToHostedEvenForSimpleEnglish() =>
        Assert.Equal("UNSUPPORTED_HOSTED", _router.Decide(Retry([Hit("customer/pricing.md", 0.95)])).ReasonCode);

    [Fact]
    public void TheRetry_IsBlocked_WhenHostedHasNoQuotaOrIsMissing()
    {
        var d = _router.Decide(Retry(quota: false));

        Assert.True(d.Blocked);
        Assert.Equal("UNSUPPORTED_BLOCKED", d.ReasonCode);
    }

    [Fact]
    public void TheRetry_IsBlocked_WhenTheBestChunkIsConfidential()
    {
        var d = _router.Decide(Retry([Hit("hr/salary-bands.md", 0.9)]));

        Assert.True(d.Blocked);
        Assert.Equal("UNSUPPORTED_BLOCKED", d.ReasonCode);
    }

    [Fact]
    public void TheRetry_WithholdsTrailingConfidentialChunks_FromHosted()
    {
        var d = _router.Decide(Retry([Hit("customer/pricing.md", 0.9), Hit("hr/leave.md", 0.5)]));

        Assert.Equal("UNSUPPORTED_HOSTED", d.ReasonCode);
        Assert.Equal(["hr/leave.md"], d.WithheldSources);
    }
}
