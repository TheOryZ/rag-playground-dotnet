using RagPlayground.Core.Ingestion;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Ingestion;

public sealed class IngestionServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rag-ingest-" + Guid.NewGuid().ToString("N"));
    private readonly InMemoryChunkStore _store = new();
    private readonly FakeEmbeddingGenerator _embedder = new();
    private readonly IngestionService _service;

    public IngestionServiceTests()
    {
        Directory.CreateDirectory(_root);
        _service = new IngestionService(_store, _embedder);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private const string TwoSections = "# Leave\n\nTwenty days.\n\n# Carry-over\n\nFive days.";

    [Fact]
    public async Task Ingest_EmbedsEveryChunkOnce_AndStoresThem()
    {
        Write("hr/leave.md", TwoSections);
        Write("ops/guide.md", "# Guide\n\nBody text.");

        var result = await _service.IngestAsync(_root, default);

        Assert.Equal(new IngestionResult(Documents: 2, Chunks: 3, Skipped: 0), result);
        Assert.Equal(3, _embedder.EmbeddedTexts.Count);
        Assert.Equal(3, _store.Chunks.Count);
    }

    [Fact]
    public async Task Ingest_EmbedsHeadingTogetherWithContent()
    {
        Write("hr/leave.md", "# Leave\n\nTwenty days.");

        await _service.IngestAsync(_root, default);

        Assert.Equal("Leave\nTwenty days.", Assert.Single(_embedder.EmbeddedTexts));
    }

    [Fact]
    public async Task Ingest_Twice_SkipsUnchangedChunks_WithoutCallingTheEmbedder()
    {
        Write("hr/leave.md", TwoSections);
        await _service.IngestAsync(_root, default);
        var callsAfterFirstRun = _embedder.Calls;

        var second = await _service.IngestAsync(_root, default);

        Assert.Equal(new IngestionResult(1, 2, Skipped: 2), second);
        Assert.Equal(callsAfterFirstRun, _embedder.Calls);
        Assert.Equal(2, _store.UpsertCount);
    }

    [Fact]
    public async Task Ingest_ChangedContent_ReembedsOnlyThatChunk()
    {
        Write("hr/leave.md", TwoSections);
        await _service.IngestAsync(_root, default);
        _embedder.EmbeddedTexts.Clear();

        Write("hr/leave.md", TwoSections.Replace("Five days.", "Seven days."));
        var result = await _service.IngestAsync(_root, default);

        Assert.Equal(1, result.Skipped);
        Assert.Equal("Carry-over\nSeven days.", Assert.Single(_embedder.EmbeddedTexts));
    }

    [Fact]
    public async Task Ingest_ShorterDocument_RemovesStaleChunks()
    {
        Write("hr/leave.md", "# A\n\none\n\n# B\n\ntwo\n\n# C\n\nthree");
        await _service.IngestAsync(_root, default);
        Assert.Equal(3, _store.Chunks.Count);

        Write("hr/leave.md", "# A\n\none");
        await _service.IngestAsync(_root, default);

        var remaining = Assert.Single(_store.Chunks);
        Assert.Equal(0, remaining.Key.Index);
    }

    [Fact]
    public async Task Ingest_StaleCleanup_OnlyAffectsTheChangedDocument()
    {
        Write("hr/a.md", "# A\n\none\n\n# B\n\ntwo");
        Write("hr/b.md", "# X\n\nx\n\n# Y\n\ny");
        await _service.IngestAsync(_root, default);

        Write("hr/a.md", "# A\n\none");
        await _service.IngestAsync(_root, default);

        Assert.Equal(3, _store.Chunks.Count);
        Assert.Contains(("hr/b.md", 1), _store.Chunks.Keys);
    }

    [Fact]
    public async Task Ingest_EmbedderReturnsWrongNumberOfVectors_Throws()
    {
        Write("hr/leave.md", TwoSections);
        _embedder.ForcedResultCount = 1;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.IngestAsync(_root, default));

        Assert.Contains("2", ex.Message);
        Assert.Empty(_store.Chunks);   // nothing half-written for this document
    }

    [Fact]
    public async Task Ingest_EmptyFolder_ReturnsZeroCounts()
    {
        var result = await _service.IngestAsync(_root, default);

        Assert.Equal(new IngestionResult(0, 0, 0), result);
    }

    [Fact]
    public async Task Ingest_MissingFolder_Throws()
    {
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            _service.IngestAsync(Path.Combine(_root, "nope"), default));
    }

    private sealed class ThrowingExtractor : IDocumentExtractor
    {
        public string Extension => ".bad";
        public string Extract(string path) => throw new IOException("cannot be read");
    }

    [Fact]
    public async Task AnUnreadableFile_StopsTheIngest_ByDefault()
    {
        Write("a.md", "# A\n\nText.");
        Write("scan.bad", "x");
        var service = new IngestionService(_store, _embedder, extractors: [new ThrowingExtractor()]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.IngestAsync(_root, default));

        Assert.Contains("scan.bad", ex.Message);
        Assert.Empty(_store.Chunks);
    }

    [Fact]
    public async Task WithTheCallback_AnUnreadableFileIsReported_AndEverythingElseIsIngested()
    {
        Write("a.md", "# A\n\nText.");
        Write("scan.bad", "x");
        var service = new IngestionService(_store, _embedder, extractors: [new ThrowingExtractor()]);
        var skipped = new List<string>();

        var result = await service.IngestAsync(_root, default, (path, reason) => skipped.Add($"{path}: {reason}"));

        Assert.Equal(1, result.Documents);
        Assert.Single(_store.Chunks);
        Assert.Contains("scan.bad", Assert.Single(skipped));
    }
}
