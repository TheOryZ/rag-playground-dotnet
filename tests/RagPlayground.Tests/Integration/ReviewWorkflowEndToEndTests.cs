using System.Text;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Infrastructure.Review;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Gerçek SQL Server + gerçek bge-m3: yüklenen belge inceleme kapısından geçer ve ancak karardan sonra aranabilir olur.
/// Her test kendi uydurma konusunu kullanır (paylaşılan veritabanında birbirini etkilemesin).
/// </summary>
[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class ReviewWorkflowEndToEndTests(RetrievalEndToEndFixture fixture) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rag-review-e2e-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_root, true); } catch { /* best effort */ } }

    private static readonly IDocumentExtractor[] Extractors = [new DocxExtractor(), new PdfExtractor()];

    private DocumentReviewService Service() =>
        new(_root, 1_000_000, new IngestionService(fixture.Store, fixture.Embedder, extractors: Extractors), Extractors);

    private Retriever Retriever() => new(fixture.Store, fixture.Embedder);

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private const string CleanTopic =
        "# Zorblax label printer\n\nThe Zorblax pallet-label printer must be serviced every 45 days by the depot technician.\n";

    private const string SensitiveTopic =
        "# Quillfeather pay\n\nQuillfeather band Q salary is 9,100 EUR, band R salary is 9,900 EUR and band S salary is 10,400 EUR per month.\n";

    [Fact]
    public async Task CleanUpload_BecomesSearchable()
    {
        var outcome = await Service().SubmitAsync(Bytes(CleanTopic), "zorblax.md", default);
        Assert.Equal(ReviewStatus.Stored, outcome.Status);

        var found = await Retriever().RetrieveAsync("How often must the Zorblax label printer be serviced?", default);

        var top = found.First();
        Assert.StartsWith("uploads/", top.Chunk.SourcePath);
        Assert.Contains("45 days", top.Chunk.Content);
        Assert.False(top.Chunk.Confidential);
    }

    [Fact]
    public async Task SensitiveUpload_IsNotSearchableUntilDecided_ThenItIsConfidentialAndRoutesLocal()
    {
        var service = Service();
        var submitted = await service.SubmitAsync(Bytes(SensitiveTopic), "quillfeather.md", default);
        Assert.Equal(ReviewStatus.Pending, submitted.Status);

        const string question = "What is the Quillfeather band R salary?";
        var before = await Retriever().RetrieveAsync(question, default);
        Assert.DoesNotContain(before, r => r.Chunk.Content.Contains("Quillfeather"));

        var decided = await service.DecideAsync(submitted.Id, ReviewDecision.MarkConfidential, default);
        Assert.Equal(ReviewStatus.Stored, decided.Status);

        var after = await Retriever().RetrieveAsync(question, default);
        var hit = after.First(r => r.Chunk.Content.Contains("Quillfeather"));
        Assert.True(hit.Chunk.Confidential);

        var decision = new ModelRouter(new RoutingOptions([], []))
            .Decide(new RoutingRequest(question, after, IsBatch: false, LocalHealthy: true, HostedQuotaAvailable: true));
        Assert.Equal(ModelTarget.Local, decision.Target);
        Assert.Equal("SENSITIVE_LOCAL", decision.ReasonCode);
    }

    [Fact]
    public async Task Rejected_LeavesNothingBehind()
    {
        var service = Service();
        var submitted = await service.SubmitAsync(Bytes(SensitiveTopic.Replace("Quillfeather", "Marblethorn")), "marblethorn.md", default);

        await service.DecideAsync(submitted.Id, ReviewDecision.Reject, default);

        var found = await Retriever().RetrieveAsync("What is the Marblethorn band R salary?", default);
        Assert.DoesNotContain(found, r => r.Chunk.Content.Contains("Marblethorn"));
    }

    [Fact]
    public async Task UploadedSources_NeverCollideWithDatasetSources()
    {
        var outcome = await Service().SubmitAsync(Bytes(CleanTopic.Replace("Zorblax", "Glimmerwick")), "glimmerwick.md", default);
        Assert.Equal(ReviewStatus.Stored, outcome.Status);

        var datasetSources = DocumentLoader.LoadDirectory(Path.Combine(GoldenQuestions.RepoRoot(), "data", "kestrel-haul"), Extractors)
            .Select(d => d.RelativePath).ToHashSet();
        var found = await Retriever().RetrieveAsync("How often must the Glimmerwick label printer be serviced?", default);
        var uploaded = found.Where(r => r.Chunk.Content.Contains("Glimmerwick")).ToList();

        Assert.NotEmpty(uploaded);
        Assert.All(uploaded, r =>
        {
            Assert.StartsWith("uploads/", r.Chunk.SourcePath);
            Assert.DoesNotContain(r.Chunk.SourcePath, datasetSources);
        });
    }
}
