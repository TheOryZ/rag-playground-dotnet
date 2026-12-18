using System.Text;
using RagPlayground.Infrastructure.Review;

namespace RagPlayground.Tests.Review;

public sealed class UploadStagingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rag-upload-" + Guid.NewGuid().ToString("N"));
    private UploadStaging Staging(long maxBytes = 1024) => new(_root, maxBytes);
    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    public void Dispose() { try { Directory.Delete(_root, true); } catch { /* best effort */ } }

    private IEnumerable<string> FilesOnDisk() =>
        Directory.Exists(_root) ? Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories) : [];

    private void AssertInsideStaging(StagedUpload upload)
    {
        var staging = Path.GetFullPath(Path.Combine(_root, "staging")) + Path.DirectorySeparatorChar;
        Assert.StartsWith(staging, Path.GetFullPath(upload.StagedPath), StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(upload.StagedPath));
    }

    [Fact]
    public async Task Stages_MarkdownWithServerGeneratedName()
    {
        var upload = await Staging().StageAsync(Bytes("# Policy\nText"), "My Policy.md", CancellationToken.None);

        AssertInsideStaging(upload);
        Assert.Equal("My Policy", upload.Label);
        Assert.Equal(".md", upload.Extension);
        Assert.Equal(upload.Id.ToString("N") + ".md", Path.GetFileName(upload.StagedPath));
        Assert.Equal("# Policy\nText", await File.ReadAllTextAsync(upload.StagedPath));
    }

    [Theory]
    [InlineData("tool.exe")]
    [InlineData("report.md.exe")]
    [InlineData("notes.txt")]
    [InlineData("noextension")]
    [InlineData("  ")]
    [InlineData("")]
    public async Task Rejects_UnsupportedExtension(string name)
    {
        await Assert.ThrowsAsync<UploadRejectedException>(() => Staging().StageAsync(Bytes("x"), name, CancellationToken.None));
        Assert.Empty(FilesOnDisk());
    }

    [Theory]
    [InlineData("a.MD", ".md")]
    [InlineData("b.DocX", ".docx")]
    [InlineData("c.pdf", ".pdf")]
    public async Task Accepts_AllowListedExtensions_CaseInsensitive(string name, string extension)
    {
        var upload = await Staging().StageAsync(Bytes("x"), name, CancellationToken.None);
        Assert.Equal(extension, upload.Extension);
    }

    [Fact]
    public async Task Rejects_TooLarge_AndLeavesNothingOnDisk()
    {
        var big = new MemoryStream(new byte[2000]);
        var ex = await Assert.ThrowsAsync<UploadTooLargeException>(() => Staging(maxBytes: 1000).StageAsync(big, "big.md", CancellationToken.None));
        Assert.Contains("1000", ex.Message);
        Assert.Empty(FilesOnDisk());
    }

    [Fact]
    public async Task Rejects_EmptyFile()
    {
        await Assert.ThrowsAsync<UploadRejectedException>(() => Staging().StageAsync(new MemoryStream(), "empty.md", CancellationToken.None));
        Assert.Empty(FilesOnDisk());
    }

    [Theory]
    [InlineData(@"..\..\x.md")]
    [InlineData("../../x.md")]
    [InlineData("/etc/x.md")]
    [InlineData(@"C:\Windows\x.md")]
    public async Task Traversal_Names_AreNeutralised(string name)
    {
        var upload = await Staging().StageAsync(Bytes("x"), name, CancellationToken.None);

        AssertInsideStaging(upload);
        Assert.Equal("x", upload.Label);
        Assert.DoesNotContain("..", upload.StagedPath.Replace(_root, ""));
    }

    [Theory]
    [InlineData("CON.md")]
    [InlineData("nul.docx")]
    [InlineData(".md")]
    public async Task ReservedWindowsNames_AndEmptyBase_GetASafeLabel(string name)
    {
        var upload = await Staging().StageAsync(Bytes("x"), name, CancellationToken.None);

        AssertInsideStaging(upload);
        Assert.Equal("document", upload.Label);
    }

    [Fact]
    public async Task LongName_IsTruncatedInLabel_NotInPath()
    {
        var upload = await Staging().StageAsync(Bytes("x"), new string('a', 500) + ".md", CancellationToken.None);

        Assert.Equal(80, upload.Label.Length);
        Assert.True(Path.GetFileName(upload.StagedPath).Length < 50);
    }

    [Fact]
    public async Task ControlCharacters_AreRemovedFromTheLabel()
    {
        var upload = await Staging().StageAsync(Bytes("x"), "pol\u0000i\ncy\t.md", CancellationToken.None);
        Assert.Equal("policy", upload.Label);
    }

    [Fact]
    public async Task Delete_RemovesTheFile()
    {
        var staging = Staging();
        var upload = await staging.StageAsync(Bytes("x"), "a.md", CancellationToken.None);
        staging.Delete(upload);
        Assert.False(File.Exists(upload.StagedPath));
    }
}
