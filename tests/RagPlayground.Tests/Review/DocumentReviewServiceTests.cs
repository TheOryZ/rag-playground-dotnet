using System.Text;
using RagPlayground.Core.Ingestion;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Infrastructure.Review;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Review;

public sealed class DocumentReviewServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rag-review-" + Guid.NewGuid().ToString("N"));
    private readonly InMemoryChunkStore _store = new();
    private static readonly IDocumentExtractor[] Extractors = [new DocxExtractor(), new PdfExtractor()];

    public void Dispose() { try { Directory.Delete(_root, true); } catch { /* best effort */ } }

    private DocumentReviewService NewService() =>
        new(_root, 1_000_000, new IngestionService(_store, new FakeEmbeddingGenerator(), extractors: Extractors), Extractors);

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private const string Clean = "# Parcel lockers\n\nParcels can be collected at the depot desk between 08:00 and 18:00.\n";
    private const string Sensitive = "# Pay\n\nBand 4 salary: 68,000 EUR per year for senior drivers.\n";

    [Fact]
    public async Task CleanMarkdown_IsStoredWithoutAskingAnyone()
    {
        var service = NewService();
        var outcome = await service.SubmitAsync(Bytes(Clean), "lockers.md", default);

        Assert.Equal(ReviewStatus.Stored, outcome.Status);
        Assert.True(outcome.Chunks > 0);
        Assert.Equal("lockers", outcome.Label);
        Assert.All(_store.Chunks.Values, c => { Assert.StartsWith("uploads/", c.SourcePath); Assert.False(c.Confidential); });
        Assert.Empty(await service.ListPendingAsync(default));
    }

    [Fact]
    public async Task SensitiveMarkdown_IsPending_AndNothingIsStored()
    {
        var service = NewService();
        var outcome = await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);

        Assert.Equal(ReviewStatus.Pending, outcome.Status);
        Assert.Equal(0, outcome.Chunks);
        Assert.Empty(_store.Chunks);
        var pending = Assert.Single(await service.ListPendingAsync(default));
        Assert.Equal(outcome.Id, pending.Id);
        Assert.Equal("pay", pending.Label);
        Assert.Contains(pending.Signals, s => s.Name == "salary-amount");
    }

    [Fact]
    public async Task Decide_MarkConfidential_StoresWithConfidentialFlag()
    {
        var service = NewService();
        var submitted = await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);

        var outcome = await service.DecideAsync(submitted.Id, ReviewDecision.MarkConfidential, default);

        Assert.Equal(ReviewStatus.Stored, outcome.Status);
        Assert.NotEmpty(_store.Chunks);
        Assert.All(_store.Chunks.Values, c => Assert.True(c.Confidential));
        Assert.Empty(await service.ListPendingAsync(default));
    }

    [Fact]
    public async Task Decide_StoreAsIs_StoresAsInternal_AsAnExplicitDecision()
    {
        var service = NewService();
        var submitted = await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);

        var outcome = await service.DecideAsync(submitted.Id, ReviewDecision.StoreAsIs, default);

        Assert.Equal(ReviewStatus.Stored, outcome.Status);
        Assert.All(_store.Chunks.Values, c => Assert.False(c.Confidential));
    }

    [Fact]
    public async Task Decide_Reject_DeletesStagedFile_AndStoresNothing()
    {
        var service = NewService();
        var submitted = await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);

        var outcome = await service.DecideAsync(submitted.Id, ReviewDecision.Reject, default);

        Assert.Equal(ReviewStatus.Rejected, outcome.Status);
        Assert.Empty(_store.Chunks);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "staging")));
        Assert.Empty(await service.ListPendingAsync(default));
    }

    [Fact]
    public async Task AlreadyConfidentialMarkdown_IsStoredConfidential_WithoutAsking()
    {
        var service = NewService();
        var outcome = await service.SubmitAsync(Bytes("---\nconfidentiality: confidential\n---\n" + Sensitive), "pay.md", default);

        Assert.Equal(ReviewStatus.Stored, outcome.Status);
        Assert.All(_store.Chunks.Values, c => Assert.True(c.Confidential));
        Assert.Empty(await service.ListPendingAsync(default));
    }

    [Fact]
    public async Task SensitiveDocx_MarkConfidential_WritesSidecar_AndChunksAreConfidential()
    {
        var docx = Path.Combine(Path.GetTempPath(), "rag-review-src-" + Guid.NewGuid().ToString("N") + ".docx");
        try
        {
            new DocxBuilder().Paragraph("Pay review", "Heading1").Paragraph("Band 4 salary: 68,000 EUR per year.").Save(docx);
            var service = NewService();
            await using var stream = File.OpenRead(docx);
            var submitted = await service.SubmitAsync(stream, "pay.docx", default);
            Assert.Equal(ReviewStatus.Pending, submitted.Status);

            var outcome = await service.DecideAsync(submitted.Id, ReviewDecision.MarkConfidential, default);

            Assert.Equal(ReviewStatus.Stored, outcome.Status);
            Assert.NotEmpty(_store.Chunks);
            Assert.All(_store.Chunks.Values, c => Assert.True(c.Confidential));
            Assert.Single(Directory.EnumerateFiles(_root, "*.docx.meta", SearchOption.AllDirectories));
        }
        finally { File.Delete(docx); }
    }

    [Fact]
    public async Task UnreadableDocx_IsHeld_WithReason_AndNothingIsStored()
    {
        var service = NewService();
        var outcome = await service.SubmitAsync(Bytes("this is not a word document"), "broken.docx", default);

        Assert.Equal(ReviewStatus.Held, outcome.Status);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Reason));
        Assert.Empty(_store.Chunks);
        Assert.Empty(await service.ListPendingAsync(default));
    }

    [Fact]
    public async Task DecideTwice_SecondCallFails_WithoutSideEffects()
    {
        var service = NewService();
        var submitted = await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);
        await service.DecideAsync(submitted.Id, ReviewDecision.MarkConfidential, default);
        var chunksBefore = _store.Chunks.Count;
        var upserts = _store.UpsertCount;

        await Assert.ThrowsAsync<ReviewAlreadyDecidedException>(() => service.DecideAsync(submitted.Id, ReviewDecision.StoreAsIs, default));

        Assert.Equal(chunksBefore, _store.Chunks.Count);
        Assert.Equal(upserts, _store.UpsertCount);
        Assert.All(_store.Chunks.Values, c => Assert.True(c.Confidential));
    }

    [Fact]
    public async Task Decide_OnAStoredCleanDocument_Fails()
    {
        var service = NewService();
        var stored = await service.SubmitAsync(Bytes(Clean), "lockers.md", default);
        await Assert.ThrowsAsync<ReviewAlreadyDecidedException>(() => service.DecideAsync(stored.Id, ReviewDecision.Reject, default));
    }

    [Fact]
    public async Task UnknownId_Fails()
    {
        await Assert.ThrowsAsync<ReviewNotFoundException>(() => NewService().DecideAsync(Guid.NewGuid(), ReviewDecision.StoreAsIs, default));
    }

    [Fact]
    public async Task PendingReview_SurvivesNewServiceInstance()
    {
        var first = NewService();
        var submitted = await first.SubmitAsync(Bytes(Sensitive), "pay.md", default);

        var restarted = NewService();
        var pending = Assert.Single(await restarted.ListPendingAsync(default));
        Assert.Equal(submitted.Id, pending.Id);

        var outcome = await restarted.DecideAsync(submitted.Id, ReviewDecision.MarkConfidential, default);
        Assert.Equal(ReviewStatus.Stored, outcome.Status);
        Assert.All(_store.Chunks.Values, c => Assert.True(c.Confidential));
    }

    [Fact]
    public async Task MissingCheckpoint_NeverStoresTheDocument()
    {
        var service = NewService();
        var submitted = await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);
        Directory.Delete(Path.Combine(_root, ".checkpoints"), true);

        var outcome = await service.DecideAsync(submitted.Id, ReviewDecision.StoreAsIs, default);

        Assert.Equal(ReviewStatus.Held, outcome.Status);
        Assert.Empty(_store.Chunks);
    }

    [Fact]
    public async Task CorruptCheckpoint_NeverStoresTheDocument()
    {
        var service = NewService();
        var submitted = await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(_root, ".checkpoints"), "*", SearchOption.AllDirectories))
            File.WriteAllText(file, "{ this is not valid json");

        var outcome = await service.DecideAsync(submitted.Id, ReviewDecision.StoreAsIs, default);

        Assert.Equal(ReviewStatus.Held, outcome.Status);
        Assert.Empty(_store.Chunks);
    }

    [Fact]
    public async Task CorruptCheckpointFolder_HoldsANewUpload_InsteadOfThrowing_OrStoring()
    {
        var service = NewService();
        await service.SubmitAsync(Bytes(Sensitive), "pay.md", default);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(_root, ".checkpoints"), "*", SearchOption.AllDirectories))
            File.WriteAllText(file, "garbage");

        var outcome = await service.SubmitAsync(Bytes(Clean), "lockers.md", default);

        Assert.Equal(ReviewStatus.Held, outcome.Status);
        Assert.Empty(_store.Chunks);
    }

    [Fact]
    public async Task UnsupportedUpload_IsRejectedByStaging_AndNothingRuns()
    {
        var service = NewService();
        await Assert.ThrowsAsync<UploadRejectedException>(() => service.SubmitAsync(Bytes("x"), "tool.exe", default));
        Assert.Empty(_store.Chunks);
    }
}
