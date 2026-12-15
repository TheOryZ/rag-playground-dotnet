using RagPlayground.Core.Models;

namespace RagPlayground.Core.Ingestion;

public static class MarkdownLoader
{
    /// <summary>Loads every *.md file under <paramref name="root"/> in a stable (ordinal) order.</summary>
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
                var text = File.ReadAllText(Path.Combine(root, relative));
                return new SourceDocument(relative, category, text);
            })
            .ToList();
    }
}
