using RagPlayground.Core.Ingestion;

namespace RagPlayground.Infrastructure.Review;

/// <summary>
/// Bir belgeyi "gizli" olarak işaretler (ADR-0005, ADR-0008): markdown'da üst bilgi bloğu, diğer türlerde yan dosya (<c>x.docx.meta</c>).
/// Güvenli taraf: bozuk bir üst bilgi bloğu olan belgeye dokunulmaz, hata fırlatılır (ayrıştırıcıyla aynı ilke). Zaten gizli olan
/// belge asla "internal"a çevrilmez; işlem tekrarlanabilirdir.
/// </summary>
public static class ConfidentialityMarker
{
    private const string Block = "---\nconfidentiality: confidential\n---\n";
    private const string SidecarSuffix = ".meta";

    public static bool IsMarkedConfidential(string filePath)
    {
        if (IsMarkdown(filePath))
            return FrontMatter.Parse(File.ReadAllText(filePath), filePath).Confidential;

        var sidecar = filePath + SidecarSuffix;
        return File.Exists(sidecar) && FrontMatter.ParseSidecar(File.ReadAllText(sidecar), sidecar);
    }

    public static void MarkConfidential(string filePath)
    {
        if (!IsMarkdown(filePath))
        {
            File.WriteAllText(filePath + SidecarSuffix, Block);
            return;
        }

        var text = File.ReadAllText(filePath);
        // Önce ayrıştır: bozuk blok (kapanmayan, tekrar eden anahtar, bilinmeyen değer) burada hata verir ve dosya değişmez.
        var (_, alreadyConfidential) = FrontMatter.Parse(text, filePath);
        if (alreadyConfidential) return;

        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var updated = HasBlock(text) ? Merge(text, newline) : Block.Replace("\n", newline) + text;

        if (!FrontMatter.Parse(updated, filePath).Confidential)
            throw new InvalidOperationException($"{filePath}: could not set the confidentiality marker safely.");
        File.WriteAllText(filePath, updated);
    }

    private static bool IsMarkdown(string path) => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    private static bool HasBlock(string text) => text.Split('\n')[0].TrimEnd('\r').Trim() == "---";

    private static string Merge(string text, string newline)
    {
        var lines = text.Split('\n').ToList();
        var close = lines.FindIndex(1, l => l.TrimEnd('\r').Trim() == "---");
        var keyIndex = lines.FindIndex(1, close - 1, l =>
        {
            var colon = l.IndexOf(':');
            return colon > 0 && l[..colon].Trim().Equals(FrontMatter.Key, StringComparison.OrdinalIgnoreCase);
        });

        var cr = newline == "\r\n" ? "\r" : "";
        if (keyIndex >= 0) lines[keyIndex] = "confidentiality: confidential" + cr;
        else lines.Insert(close, "confidentiality: confidential" + cr);
        return string.Join('\n', lines);
    }
}
