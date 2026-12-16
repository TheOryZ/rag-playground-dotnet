namespace RagPlayground.Core.Models;

/// <summary>
/// Bir belgenin, tek başına embedding'e çevrilen ve geri getirilen parçası.
/// <see cref="Content"/> yalnızca gövdedir; bölüm <see cref="Heading"/> ayrı tutulur ve parça embedding'e çevrilirken
/// başa eklenir (bkz. <see cref="TextForEmbedding"/>); böylece "24 gün" içeren bir parça, "Annual Leave Policy"
/// bölümüne ait olduğu bilgisini de taşır.
/// </summary>
public sealed record Chunk(
    string SourcePath,
    string Category,
    string Heading,
    int Index,
    string Content,
    string ContentHash)
{
    /// <summary>Embedding modeline gönderilen ve yanıtlayan modele gösterilen metin.</summary>
    public string TextForEmbedding => string.IsNullOrEmpty(Heading) ? Content : $"{Heading}\n{Content}";
}
