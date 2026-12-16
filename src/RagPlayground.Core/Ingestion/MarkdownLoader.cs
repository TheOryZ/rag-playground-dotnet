using RagPlayground.Core.Models;

namespace RagPlayground.Core.Ingestion;

public static class MarkdownLoader
{
    /// <summary><paramref name="root"/> altındaki her *.md dosyasını kararlı (ordinal) sırayla yükler.</summary>
    public static IReadOnlyList<SourceDocument> LoadDirectory(string root)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Document folder not found: {root}");

        return Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(relative =>
            {
                var slash = relative.IndexOf('/');
                var category = slash < 0 ? "" : relative[..slash];
                var (body, confidential) = FrontMatter.Parse(File.ReadAllText(Path.Combine(root, relative)), relative);
                return new SourceDocument(relative, category, body, confidential);
            })
            .ToList();
    }
}
