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
    public void Split_OverlapFallsBackToWordBoundary_WhenSentencesAreLongerThanOverlap()
    {
        // 6 sentences of about 200 characters: no whole sentence fits into a 100-character overlap.
        var sentence = string.Join(" ", Enumerable.Range(1, 30).Select(i => $"word{i:00}")) + ".";
        var text = "# T\n\n" + string.Join(" ", Enumerable.Repeat(sentence, 6));

        var chunks = Chunker.Split(Doc(text), maxChars: 800, overlapChars: 100);

        Assert.True(chunks.Count >= 2);
        var next = chunks[1].Content;
        var start = chunks[0].Content.LastIndexOf(next[..20], StringComparison.Ordinal);
        Assert.True(start > 0, "start of chunk 2 must appear inside chunk 1");
        Assert.Equal(' ', chunks[0].Content[start - 1]);                         // begins at a word boundary
        Assert.True(chunks[0].Content.Length - start <= 100);                    // overlap is at most overlapChars
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 800));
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
        var docs = DocumentLoader.LoadDirectory(root);
        var all = docs.SelectMany(d => Chunker.Split(d)).ToList();

        output.WriteLine($"documents={docs.Count} chunks={all.Count} max={all.Max(c => c.Content.Length)} " +
                         $"avg={all.Average(c => c.Content.Length):F0}");
        Assert.True(docs.Count >= 22);
        Assert.All(all, c => Assert.True(c.Content.Length <= 800));
        Assert.All(docs, d => Assert.Contains(all, c => c.SourcePath == d.RelativePath));
    }

    [Fact]
    public void Split_RealDataset_LongDocuments_ProduceOverlappingChunks()
    {
        var docs = DocumentLoader.LoadDirectory(FindDatasetRoot());
        var overlapping = new List<string>();

        foreach (var doc in docs)
        {
            var chunks = Chunker.Split(doc, maxChars: 800, overlapChars: 100);
            for (var i = 1; i < chunks.Count; i++)
            {
                var (previous, next) = (chunks[i - 1], chunks[i]);
                if (previous.Heading != next.Heading) continue;
                var start = previous.Content.LastIndexOf(next.Content[..25], StringComparison.Ordinal);
                if (start >= 0 && previous.Content.Length - start <= 110)
                    overlapping.Add($"{doc.RelativePath} [{previous.Index}->{next.Index}]");
            }
        }

        output.WriteLine("overlapping pairs: " + string.Join(", ", overlapping));
        Assert.Contains(overlapping, o => o.StartsWith("operations/business-continuity-plan.md"));
        Assert.Contains(overlapping, o => o.StartsWith("compliance/subcontractor-carrier-handbook.md"));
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

    [Fact]
    public void Chunks_InheritTheConfidentialityOfTheDocument()
    {
        var doc = new SourceDocument("hr/salary.md", "hr", "# Salary\n\nText.", Confidential: true);

        Assert.All(Chunker.Split(doc), c => Assert.True(c.Confidential));
    }

    [Fact]
    public void Chunks_OfAnInternalDocument_AreNotConfidential() =>
        Assert.All(Chunker.Split(new SourceDocument("hr/leave.md", "hr", "# Leave\n\nText.")), c => Assert.False(c.Confidential));

    [Fact]
    public void TheHash_ChangesWhenOnlyTheConfidentialityChanges_SoTheChunkIsStoredAgain()
    {
        var internalHash = Chunker.Split(new SourceDocument("a.md", "x", "# T\n\nSame text.")).Single().ContentHash;
        var confidentialHash = Chunker.Split(new SourceDocument("a.md", "x", "# T\n\nSame text.", Confidential: true)).Single().ContentHash;

        Assert.NotEqual(internalHash, confidentialHash);
    }

    [Fact]
    public void TheHash_OfAnInternalChunk_IsUnchangedFromBefore_SoExistingRowsAreNotEmbeddedAgain()
    {
        var chunk = Chunker.Split(new SourceDocument("a.md", "x", "# T\n\nSame text.")).Single();
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("T\nSame text.")));

        Assert.Equal(expected, chunk.ContentHash);
    }

    private const string Faq = "# FAQ\n\n**What are the hours?** 08:00 to 20:00.\n\n**How big may a parcel be?** **120 x 80 x 80 cm**.\n\n**Do you deliver to pickup points?** Yes, for **7 days**.";

    [Fact]
    public void EachQuestionAnswerEntry_BecomesItsOwnChunk()
    {
        var chunks = Chunker.Split(new SourceDocument("faq.md", "customer", Faq));

        Assert.Equal(3, chunks.Count);
        Assert.StartsWith("**What are the hours?**", chunks[0].Content);
        Assert.StartsWith("**How big may a parcel be?**", chunks[1].Content);
        Assert.StartsWith("**Do you deliver to pickup points?**", chunks[2].Content);
        Assert.All(chunks, c => Assert.Equal("FAQ", c.Heading));
    }

    [Fact]
    public void QuestionEntries_DoNotMergeWithNormalParagraphsAround_Them()
    {
        var text = "# FAQ\n\nIntro paragraph.\n\n**Is it open?** Yes.\n\nClosing paragraph.";

        var chunks = Chunker.Split(new SourceDocument("faq.md", "x", text));

        Assert.Equal(new[] { "Intro paragraph.", "**Is it open?** Yes.", "Closing paragraph." }, chunks.Select(c => c.Content));
    }

    [Fact]
    public void BoldTextThatIsNotAQuestion_StillMergesNormally()
    {
        var text = "# T\n\n**Note:** first.\n\nSecond paragraph.";

        Assert.Single(Chunker.Split(new SourceDocument("a.md", "x", text)));
    }

    [Fact]
    public void ATurkishQuestionEntry_IsDetectedToo()
    {
        var text = "# SSS\n\n**Destek saatleri nedir?** 08:00-20:00.\n\n**Evde değilsem ne olur?** Yeniden denenir.";

        Assert.Equal(2, Chunker.Split(new SourceDocument("sss.md", "x", text)).Count);
    }

    // ---- pages (PDF): the extractor puts "\f<page>" on a line of its own before each page's text (ADR-0009)
    private static IReadOnlyList<Chunk> SplitPages(string text) => Chunker.Split(new SourceDocument("docs/a.pdf", "docs", text));

    [Fact]
    public void PageMarkers_SetThePageOfEachChunk_AndNeverAppearInTheText()
    {
        var chunks = SplitPages("# Guide\n\n\f1\n\nFirst page text.\n\n\f2\n\nSecond page text.");

        Assert.Equal([1, 2], chunks.Select(c => c.Page));
        Assert.Equal(["First page text.", "Second page text."], chunks.Select(c => c.Content));
        Assert.All(chunks, c => Assert.DoesNotContain('\f', c.TextForEmbedding));
    }

    [Fact]
    public void AChunk_NeverSpansTwoPages_EvenWhenBothWouldFitInOneChunk()
    {
        var chunks = SplitPages("\f1\n\nShort one.\n\n\f2\n\nShort two.");

        Assert.Equal(2, chunks.Count);
    }

    [Fact]
    public void TheHeading_IsKept_AcrossAPageBreak_AndAHeadingOnALaterPageIsNotAppliedBackwards()
    {
        var chunks = SplitPages("\f1\n\n# Leave\n\nOn page one.\n\n\f2\n\nStill leave.\n\n## Carry-over\n\nNew rule.");

        Assert.Equal(["Leave", "Leave", "Leave > Carry-over"], chunks.Select(c => c.Heading));
        Assert.Equal([1, 2, 2], chunks.Select(c => c.Page));
    }

    [Fact]
    public void AnOversizedBlock_OnAPage_GivesAllItsPiecesThatPage()
    {
        var sentences = string.Join(" ", Enumerable.Range(0, 40).Select(i => $"This is sentence number {i} of a long paragraph."));

        var chunks = SplitPages($"\f4\n\n{sentences}");

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.Equal(4, c.Page));
    }

    [Fact]
    public void WithoutMarkers_ThePageIsNull()
    {
        Assert.All(Chunker.Split(new SourceDocument("a.md", "x", "# T\n\nText.")), c => Assert.Null(c.Page));
    }

    [Fact]
    public void TheSameText_OnAnotherPage_HasAnotherHash_SoTheStoredPageIsUpdated()
    {
        var onTwo = SplitPages("\f2\n\nSame text.").Single();
        var onThree = SplitPages("\f3\n\nSame text.").Single();

        Assert.NotEqual(onTwo.ContentHash, onThree.ContentHash);
    }

    [Fact]
    public void ChunkIndexes_AreContinuousAcrossPages() =>
        Assert.Equal([0, 1, 2], SplitPages("\f1\n\nA.\n\n\f2\n\nB.\n\n\f3\n\nC.").Select(c => c.Index));
}
