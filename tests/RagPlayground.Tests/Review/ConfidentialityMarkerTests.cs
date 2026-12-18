using RagPlayground.Core.Ingestion;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Infrastructure.Review;

namespace RagPlayground.Tests.Review;

public sealed class ConfidentialityMarkerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rag-marker-" + Guid.NewGuid().ToString("N"));
    public ConfidentialityMarkerTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    private string Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static readonly IDocumentExtractor[] Extractors = [new DocxExtractor(), new PdfExtractor()];

    private bool LoadedAsConfidential(string name) =>
        DocumentLoader.LoadDirectory(_dir, Extractors).Single(d => d.RelativePath == name).Confidential;

    [Fact]
    public void Markdown_WithoutFrontMatter_GetsMarkerAndLoaderReadsConfidential()
    {
        var path = Write("a.md", "# Title\nBody text.\n");
        ConfidentialityMarker.MarkConfidential(path);

        Assert.True(LoadedAsConfidential("a.md"));
        var loaded = DocumentLoader.LoadDirectory(_dir, Extractors).Single();
        Assert.StartsWith("# Title", loaded.Text);
    }

    [Fact]
    public void Markdown_WithFrontMatter_MarkerIsMerged_AndOtherKeysSurvive()
    {
        var path = Write("b.md", "---\ntitle: Depot guide\nowner: ops\n---\n# Heading\nText\n");
        ConfidentialityMarker.MarkConfidential(path);

        var text = File.ReadAllText(path);
        Assert.Contains("title: Depot guide", text);
        Assert.Contains("owner: ops", text);
        Assert.Equal(1, text.Split("confidentiality", StringSplitOptions.None).Length - 1);
        Assert.True(LoadedAsConfidential("b.md"));
    }

    [Fact]
    public void Markdown_ExplicitInternal_IsReplaced_NotDuplicated()
    {
        var path = Write("c.md", "---\nconfidentiality: internal\n---\nText\n");
        ConfidentialityMarker.MarkConfidential(path);

        Assert.Equal(1, File.ReadAllText(path).Split("confidentiality", StringSplitOptions.None).Length - 1);
        Assert.True(LoadedAsConfidential("c.md"));
    }

    [Fact]
    public void Markdown_WithWindowsLineEndings_KeepsThem()
    {
        var path = Write("d.md", "---\r\ntitle: x\r\n---\r\nText\r\n");
        ConfidentialityMarker.MarkConfidential(path);

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.True(LoadedAsConfidential("d.md"));
    }

    [Fact]
    public void Markdown_WithBrokenFrontMatter_FailsClosed_AndLeavesTheFileUntouched()
    {
        const string broken = "---\ntitle: x\nno closing block\n";
        var path = Write("e.md", broken);

        Assert.Throws<InvalidOperationException>(() => ConfidentialityMarker.MarkConfidential(path));
        Assert.Equal(broken, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("operations/depot-facilities-guide.docx", "x.docx")]
    [InlineData("customer/parcel-locker-guide.pdf", "x.pdf")]
    public void DocxAndPdf_GetSidecar_AndLoaderReadsConfidential(string datasetFile, string target)
    {
        File.Copy(Path.Combine(GoldenQuestions.RepoRoot(), "data", "kestrel-haul", datasetFile), Path.Combine(_dir, target));
        var path = Path.Combine(_dir, target);

        Assert.False(ConfidentialityMarker.IsMarkedConfidential(path));
        ConfidentialityMarker.MarkConfidential(path);

        Assert.True(File.Exists(path + ".meta"));
        Assert.True(ConfidentialityMarker.IsMarkedConfidential(path));
        Assert.True(LoadedAsConfidential(target));
    }

    [Fact]
    public void AlreadyMarked_IsIdempotent_AndNeverDowngrades()
    {
        var path = Write("f.md", "---\nconfidentiality: confidential\n---\nText\n");
        var before = File.ReadAllText(path);

        ConfidentialityMarker.MarkConfidential(path);
        ConfidentialityMarker.MarkConfidential(path);

        Assert.Equal(before, File.ReadAllText(path));
        Assert.True(LoadedAsConfidential("f.md"));
    }

    [Fact]
    public void IsMarkedConfidential_ReadsMarkdownFrontMatter_AndInternalIsFalse()
    {
        Assert.True(ConfidentialityMarker.IsMarkedConfidential(Write("g.md", "---\nconfidentiality: confidential\n---\nx\n")));
        Assert.False(ConfidentialityMarker.IsMarkedConfidential(Write("h.md", "---\nconfidentiality: internal\n---\nx\n")));
        Assert.False(ConfidentialityMarker.IsMarkedConfidential(Write("i.md", "plain\n")));
    }
}
