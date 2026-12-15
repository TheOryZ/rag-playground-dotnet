namespace RagPlayground.Core.Models;

/// <summary>A document loaded from disk. <paramref name="Category"/> is the first folder name ("hr", "operations"...).</summary>
public sealed record SourceDocument(string RelativePath, string Category, string Text);
