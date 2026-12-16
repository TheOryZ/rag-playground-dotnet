using RagPlayground.Core.Ingestion;

namespace RagPlayground.Tests.Ingestion;

public sealed class MarkdownLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rag-loader-" + Guid.NewGuid().ToString("N"));

    public MarkdownLoaderTests() => Directory.CreateDirectory(_root);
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

        var docs = MarkdownLoader.LoadDirectory(_root);

        Assert.Equal(new[] { "hr/leave.md", "operations/deep/guide.md" }, docs.Select(d => d.RelativePath));
        Assert.Equal(new[] { "hr", "operations" }, docs.Select(d => d.Category));
    }

    [Fact]
    public void LoadDirectory_FileInRoot_HasEmptyCategory_AndNonMarkdownIsIgnored()
    {
        Write("readme.md", "# Root");
        Write("notes.txt", "ignored");

        var doc = Assert.Single(MarkdownLoader.LoadDirectory(_root));

        Assert.Equal("", doc.Category);
        Assert.Equal("readme.md", doc.RelativePath);
    }

    [Fact]
    public void LoadDirectory_MissingFolder_ThrowsDirectoryNotFound()
    {
        Assert.Throws<DirectoryNotFoundException>(() => MarkdownLoader.LoadDirectory(Path.Combine(_root, "nope")));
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

            var docs = MarkdownLoader.LoadDirectory(root).ToDictionary(d => d.RelativePath);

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

            var ex = Assert.Throws<InvalidOperationException>(() => MarkdownLoader.LoadDirectory(root));

            Assert.Contains("bad.md", ex.Message);
        }
        finally { Directory.Delete(root, true); }
    }
}
