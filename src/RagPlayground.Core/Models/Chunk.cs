namespace RagPlayground.Core.Models;

/// <summary>
/// A piece of a document that is embedded and retrieved on its own.
/// <see cref="Content"/> is the body only; the section <see cref="Heading"/> is kept separately and is
/// prepended when the chunk is embedded (see <see cref="TextForEmbedding"/>), so a chunk about "24 days"
/// still carries the knowledge that it belongs to "Annual Leave Policy".
/// </summary>
public sealed record Chunk(
    string SourcePath,
    string Category,
    string Heading,
    int Index,
    string Content,
    string ContentHash)
{
    /// <summary>The text that is sent to the embedding model and shown to the answering model.</summary>
    public string TextForEmbedding => string.IsNullOrEmpty(Heading) ? Content : $"{Heading}\n{Content}";
}
