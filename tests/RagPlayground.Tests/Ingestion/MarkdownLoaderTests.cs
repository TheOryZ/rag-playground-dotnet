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
}
