using System.Text.RegularExpressions;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Models;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Ingestion;

public class ChunkerTests(ITestOutputHelper output)
{
    private static SourceDocument Doc(string text, string path = "hr/test.md", string category = "hr") =>
        new(path, category, text);

    // 30 sentences of exactly 49 characters each (about 1500 characters in one paragraph).
    private static string LongParagraph() =>
        string.Join(" ", Enumerable.Range(1, 30).Select(i => $"This is sentence number {i:00} of the long paragraph."));

    [Fact]
    public void Split_KeepsHeadingWithEachChunk()
    {
        var chunks = Chunker.Split(Doc("# Leave\n\nTwenty days.\n\n## Carry-over\n\nFive days."));

        Assert.Equal(2, chunks.Count);
        Assert.Equal("Leave", chunks[0].Heading);
        Assert.Equal("Leave > Carry-over", chunks[1].Heading);
        Assert.Equal("Five days.", chunks[1].Content);
    }

    [Fact]
    public void Split_SmallBlocks_ArePackedTogetherUpToMax()
    {
        var chunks = Chunker.Split(Doc("# T\n\nFirst paragraph.\n\nSecond paragraph.\n\nThird paragraph."));

        var chunk = Assert.Single(chunks);
        Assert.Equal("First paragraph.\n\nSecond paragraph.\n\nThird paragraph.", chunk.Content);
    }

    [Fact]
    public void Split_NeverExceedsMaxChars_ForPunctuatedParagraph()
    {
        var chunks = Chunker.Split(Doc("# T\n\n" + LongParagraph()), maxChars: 800);

        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 800, $"chunk {c.Index} has {c.Content.Length} chars"));
    }

    [Theory]
    [InlineData("word ", 5000)]   // long text without any sentence punctuation
    [InlineData("x", 5000)]       // one huge "word" without any whitespace
    public void Split_NeverExceedsMaxChars_ForTextWithoutHeadingsOrPunctuation(string unit, int repeat)
    {
        var text = string.Concat(Enumerable.Repeat(unit, repeat));

        var chunks = Chunker.Split(Doc(text), maxChars: 800);

        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 800));
        Assert.All(chunks, c => Assert.Equal("", c.Heading));
    }

    [Fact]
    public void Split_OversizedParagraph_OverlapsAtSentenceBoundary()
    {
        var chunks = Chunker.Split(Doc("# T\n\n" + LongParagraph()), maxChars: 800, overlapChars: 100);

        var lastSentenceOfFirst = Regex.Split(chunks[0].Content, @"(?<=\.)\s+").Last();
        Assert.StartsWith("This is sentence", chunks[1].Content);              // starts on a sentence boundary
        var position = chunks[1].Content.IndexOf(lastSentenceOfFirst, StringComparison.Ordinal);
        Assert.InRange(position, 0, 100);                                      // shared text is at the start
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 800));
    }

    [Fact]
    public void Split_OverlapZero_ProducesNoSharedText()
    {
        var chunks = Chunker.Split(Doc("# T\n\n" + LongParagraph()), maxChars: 800, overlapChars: 0);

        var lastSentenceOfFirst = Regex.Split(chunks[0].Content, @"(?<=\.)\s+").Last();
        Assert.DoesNotContain(lastSentenceOfFirst, chunks[1].Content);
    }

    [Fact]
    public void Split_Overlap_NeverCrossesHeadings()
    {
        var chunks = Chunker.Split(Doc("# One\n\nAlpha text here.\n\n# Two\n\nBeta text here."), overlapChars: 100);

        Assert.Equal(2, chunks.Count);
        Assert.DoesNotContain("Alpha", chunks[1].Content);
    }

    [Fact]
    public void Split_ChunkIndexes_AreSequentialAcrossSections()
    {
        var chunks = Chunker.Split(Doc("# A\n\none\n\n# B\n\ntwo\n\n# C\n\nthree"));

        Assert.Equal(new[] { 0, 1, 2 }, chunks.Select(c => c.Index));
    }

    [Fact]
    public void Split_SameInput_ProducesSameHashes_AndDifferentContentDiffers()
    {
        var a1 = Chunker.Split(Doc("# T\n\nSame text."));
        var a2 = Chunker.Split(Doc("# T\n\nSame text."));
        var b = Chunker.Split(Doc("# T\n\nOther text."));

        Assert.Equal(a1[0].ContentHash, a2[0].ContentHash);
        Assert.NotEqual(a1[0].ContentHash, b[0].ContentHash);
        Assert.Equal(64, a1[0].ContentHash.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\n  ")]
    [InlineData("# Only a heading")]
    public void Split_NoBody_ReturnsNoChunks(string text)
    {
        Assert.Empty(Chunker.Split(Doc(text)));
    }

    [Fact]
    public void Split_CarriesSourcePathAndCategory()
    {
        var chunk = Chunker.Split(Doc("# T\n\nBody.", "ops/guide.md", "ops")).Single();

        Assert.Equal("ops/guide.md", chunk.SourcePath);
        Assert.Equal("ops", chunk.Category);
    }

    [Fact]
    public void Split_RealDataset_AllChunksWithinLimit_AndEveryDocumentProducesChunks()
    {
        var root = FindDatasetRoot();
        var docs = MarkdownLoader.LoadDirectory(root);
        var all = docs.SelectMany(d => Chunker.Split(d)).ToList();

        output.WriteLine($"documents={docs.Count} chunks={all.Count} max={all.Max(c => c.Content.Length)} " +
                         $"avg={all.Average(c => c.Content.Length):F0}");
        Assert.True(docs.Count >= 20);
        Assert.All(all, c => Assert.True(c.Content.Length <= 800));
        Assert.All(docs, d => Assert.Contains(all, c => c.SourcePath == d.RelativePath));
    }

    private static string FindDatasetRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "kestrel-haul")))
            dir = dir.Parent;
        return dir is null
            ? throw new DirectoryNotFoundException("data/kestrel-haul not found above the test binaries.")
            : Path.Combine(dir.FullName, "data", "kestrel-haul");
    }
}
