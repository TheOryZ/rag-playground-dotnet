using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Models;

namespace RagPlayground.Tests.Ingestion;

public sealed class DocumentLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rag-loader-" + Guid.NewGuid().ToString("N"));

    public DocumentLoaderTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void LoadDirectory_SetsCategoryFromFirstFolder_AndUsesForwardSlashes()
    {
        Write("hr/leave.md", "# Leave");
        Write("operations/deep/guide.md", "# Guide");

        var docs = DocumentLoader.LoadDirectory(_root);

        Assert.Equal(new[] { "hr/leave.md", "operations/deep/guide.md" }, docs.Select(d => d.RelativePath));
        Assert.Equal(new[] { "hr", "operations" }, docs.Select(d => d.Category));
    }

    [Fact]
    public void LoadDirectory_FileInRoot_HasEmptyCategory_AndNonMarkdownIsIgnored()
    {
        Write("readme.md", "# Root");
        Write("notes.txt", "ignored");

        var doc = Assert.Single(DocumentLoader.LoadDirectory(_root));

        Assert.Equal("", doc.Category);
        Assert.Equal("readme.md", doc.RelativePath);
    }

    [Fact]
    public void LoadDirectory_MissingFolder_ThrowsDirectoryNotFound()
    {
        Assert.Throws<DirectoryNotFoundException>(() => DocumentLoader.LoadDirectory(Path.Combine(_root, "nope")));
    }

    [Fact]
    public void LoadDirectory_ReadsTheConfidentialityMarker_AndStripsFrontMatter()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "hr"));
            File.WriteAllText(Path.Combine(root, "hr", "salary.md"), "---\nconfidentiality: confidential\n---\n# Salary\nText");
            File.WriteAllText(Path.Combine(root, "hr", "leave.md"), "# Leave\nText");

            var docs = DocumentLoader.LoadDirectory(root).ToDictionary(d => d.RelativePath);

            Assert.True(docs["hr/salary.md"].Confidential);
            Assert.StartsWith("# Salary", docs["hr/salary.md"].Text);
            Assert.False(docs["hr/leave.md"].Confidential);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void LoadDirectory_AMalformedMarker_FailsWholeLoad_NamingTheFile()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "bad.md"), "---\nconfidentiality: confidencial\n---\nText");

            var ex = Assert.Throws<InvalidOperationException>(() => DocumentLoader.LoadDirectory(root));

            Assert.Contains("bad.md", ex.Message);
        }
        finally { Directory.Delete(root, true); }
    }

    // ---- other file types (extractors) and their sidecar marker (ADR-0008)
    private sealed class FakeExtractor(string extension = ".docx", Func<string, string>? extract = null) : IDocumentExtractor
    {
        public string Extension { get; } = extension;
        public string Extract(string path) => extract is null ? "# Extracted\nbody of " + Path.GetFileName(path) : extract(path);
    }

    private IReadOnlyList<SourceDocument> Load(params IDocumentExtractor[] extractors) => DocumentLoader.LoadDirectory(_root, extractors);

    [Fact]
    public void AFileWithAnExtractor_IsLoaded_WithItsRealExtension_AndSortedWithMarkdown()
    {
        Write("hr/b.md", "# B");
        Write("hr/a.docx", "binary");

        var docs = Load(new FakeExtractor());

        Assert.Equal(["hr/a.docx", "hr/b.md"], docs.Select(d => d.RelativePath));
        Assert.Equal("hr", docs[0].Category);
        Assert.Equal("# Extracted\nbody of a.docx", docs[0].Text);
        Assert.False(docs[0].Confidential);
    }

    [Fact]
    public void WithoutAnExtractor_TheFileIsIgnored_AsBefore()
    {
        Write("a.docx", "binary");

        Assert.Empty(DocumentLoader.LoadDirectory(_root));
    }

    [Fact]
    public void TheExtension_IsMatchedIgnoringCase()
    {
        Write("A.DOCX", "binary");

        Assert.Equal("A.DOCX", Assert.Single(Load(new FakeExtractor())).RelativePath);
    }

    [Fact]
    public void OfficeLockFiles_AreSkipped()
    {
        Write("~$a.docx", "lock");
        Write("a.docx", "binary");

        Assert.Equal("a.docx", Assert.Single(Load(new FakeExtractor())).RelativePath);
    }

    [Fact]
    public void ASidecar_MarksTheDocumentConfidential_AndIsNotLoadedAsADocument()
    {
        Write("hr/salary.docx", "binary");
        Write("hr/salary.docx.meta", "---\nconfidentiality: confidential\n---\n");
        Write("hr/leave.docx", "binary");

        var docs = Load(new FakeExtractor()).ToDictionary(d => d.RelativePath);

        Assert.True(docs["hr/salary.docx"].Confidential);
        Assert.False(docs["hr/leave.docx"].Confidential);
        Assert.Equal(2, docs.Count);
    }

    [Theory]
    [InlineData("---\nconfidentiality: confidencial\n---\n")]   // typo
    [InlineData("confidentiality: confidential\n")]                 // no front matter block: would be ignored silently
    [InlineData("")]
    [InlineData("---\nconfidentiality: confidential\n")]          // never closed
    public void AMalformedSidecar_FailsTheWholeLoad_NamingTheFile(string sidecar)
    {
        Write("hr/salary.docx", "binary");
        Write("hr/salary.docx.meta", sidecar);

        var ex = Assert.Throws<InvalidOperationException>(() => Load(new FakeExtractor()));

        Assert.Contains("salary.docx.meta", ex.Message);
    }

    [Fact]
    public void ASidecar_WithoutItsDocument_FailsTheLoad_SoATypoInTheFileNameCannotMakeItPublic()
    {
        Write("hr/salary.docx", "binary");
        Write("hr/salery.docx.meta", "---\nconfidentiality: confidential\n---\n");

        var ex = Assert.Throws<InvalidOperationException>(() => Load(new FakeExtractor()));

        Assert.Contains("salery.docx.meta", ex.Message);
    }

    [Fact]
    public void ASidecar_NextToAMarkdownFile_FailsTheLoad_BecauseMarkdownCarriesItsOwnMarker()
    {
        Write("a.md", "# A");
        Write("a.md.meta", "---\nconfidentiality: confidential\n---\n");

        var ex = Assert.Throws<InvalidOperationException>(() => Load(new FakeExtractor()));

        Assert.Contains("a.md.meta", ex.Message);
    }

    [Fact]
    public void WhenTheExtractorFails_TheLoadFails_NamingTheFile_AndKeepingTheCause()
    {
        Write("hr/broken.docx", "binary");
        var extractor = new FakeExtractor(extract: _ => throw new IOException("not a zip"));

        var ex = Assert.Throws<InvalidOperationException>(() => Load(extractor));

        Assert.Contains("hr/broken.docx", ex.Message);
        Assert.IsType<IOException>(ex.InnerException);
    }

    // ---- optional: skip unreadable files instead of stopping the load
    private IReadOnlyList<SourceDocument> LoadSkipping(List<(string Path, string Reason)> skipped, params IDocumentExtractor[] extractors) =>
        DocumentLoader.LoadDirectory(_root, extractors, (path, reason) => skipped.Add((path, reason)));

    [Fact]
    public void WithACallback_AnUnreadableFileIsSkippedAndReported_AndTheRestIsLoaded()
    {
        Write("a.md", "# A");
        Write("hr/broken.docx", "binary");
        Write("hr/fine.docx", "binary");
        var skipped = new List<(string Path, string Reason)>();
        var extractor = new FakeExtractor(extract: path => Path.GetFileName(path) == "broken.docx" ? throw new IOException("no text layer") : "# Ok");

        var docs = LoadSkipping(skipped, extractor);

        Assert.Equal(["a.md", "hr/fine.docx"], docs.Select(d => d.RelativePath));
        var one = Assert.Single(skipped);
        Assert.Equal("hr/broken.docx", one.Path);
        Assert.Contains("no text layer", one.Reason);
    }

    [Fact]
    public void WithACallback_ABrokenSidecarIsStillFatal_BecauseItIsAConfidentialityError()
    {
        Write("hr/salary.docx", "binary");
        Write("hr/salary.docx.meta", "---\nconfidentiality: confidencial\n---\n");

        var ex = Assert.Throws<InvalidOperationException>(() => LoadSkipping([], new FakeExtractor()));

        Assert.Contains("salary.docx.meta", ex.Message);
    }

    [Fact]
    public void WithACallback_AnOrphanSidecarIsStillFatal()
    {
        Write("hr/salery.docx.meta", "---\nconfidentiality: confidential\n---\n");

        Assert.Throws<InvalidOperationException>(() => LoadSkipping([], new FakeExtractor()));
    }

    [Fact]
    public void ASkippedFile_WithAValidSidecar_DoesNotMakeTheSidecarAnOrphan()
    {
        Write("hr/broken.docx", "binary");
        Write("hr/broken.docx.meta", "---\nconfidentiality: confidential\n---\n");
        var skipped = new List<(string Path, string Reason)>();

        var docs = LoadSkipping(skipped, new FakeExtractor(extract: _ => throw new IOException("unreadable")));

        Assert.Empty(docs);
        Assert.Single(skipped);
    }
}
