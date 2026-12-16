namespace RagPlayground.Core.Models;

/// <summary>
/// Diskten yüklenen belge. <paramref name="Category"/> ilk klasör adıdır ("hr", "operations"...).
/// <paramref name="Confidential"/>: belgenin başındaki üst bilgi bloğundan gelir (bkz. <see cref="Ingestion.FrontMatter"/>); <paramref name="Text"/> üst bilgi bloğunu içermez.
/// </summary>
public sealed record SourceDocument(string RelativePath, string Category, string Text, bool Confidential = false);
