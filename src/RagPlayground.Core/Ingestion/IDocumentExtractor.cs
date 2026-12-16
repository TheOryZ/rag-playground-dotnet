namespace RagPlayground.Core.Ingestion;

/// <summary>
/// Markdown dışındaki bir dosya türünden (Word, ileride PDF) metin çıkarır. Çıktı markdown'a benzer olmalıdır
/// (başlıklar "#", listeler "-", tablolar "|"), çünkü <see cref="Chunker"/> başlık yapısına göre böler.
/// Çıkarıcı yalnızca metni üretir; gizlilik işareti dosyanın yan dosyasından (<c>x.docx.meta</c>) okunur (ADR-0008).
/// </summary>
public interface IDocumentExtractor
{
    /// <summary>Küçük harfle, noktayla başlayan uzantı, örneğin ".docx".</summary>
    string Extension { get; }

    /// <summary>Dosyanın metnini döndürür. Okunamayan dosyada istisna fırlatabilir; yükleyici bunu dosya adıyla sarar.</summary>
    string Extract(string path);
}
