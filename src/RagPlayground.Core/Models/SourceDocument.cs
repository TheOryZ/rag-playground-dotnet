namespace RagPlayground.Core.Models;

/// <summary>Diskten yüklenen belge. <paramref name="Category"/> ilk klasör adıdır ("hr", "operations"...).</summary>
public sealed record SourceDocument(string RelativePath, string Category, string Text);
