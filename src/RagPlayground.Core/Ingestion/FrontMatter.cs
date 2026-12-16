namespace RagPlayground.Core.Ingestion;

/// <summary>
/// Markdown belgesinin başındaki isteğe bağlı üst bilgi bloğunu okur:
/// <code>
/// ---
/// confidentiality: confidential
/// ---
/// </code>
/// Gizlilik kararını belgenin sahibi verir (klasör veya yapılandırma listesi değil). İşaret yoksa belge "internal" (gizli değil) sayılır.
/// Güvenli taraf: bilinmeyen bir değer ("confidencial"), kapanmayan blok, iki nokta üst üste içermeyen satır veya tekrar eden anahtar
/// SESSİZCE yok sayılmaz, hata fırlatılır; çünkü yazım hatası gizli bir belgeyi herkese açık hale getirmemelidir.
/// Bilinmeyen diğer anahtarlar yok sayılır. Blok yalnızca belgenin İLK satırı <c>---</c> ise başlar.
/// </summary>
public static class FrontMatter
{
    public const string Key = "confidentiality";

    /// <summary>
    /// Yan dosya (<c>x.docx.meta</c>) için: içerik MUTLAKA <c>---</c> bloğuyla başlamalıdır. Blok olmayan bir yan dosya
    /// ("confidentiality: confidential" tek başına) <see cref="Parse"/> ile sessizce "gizli değil" sayılırdı; burada hata verir.
    /// </summary>
    public static bool ParseSidecar(string text, string path)
    {
        if (text.Split('\n')[0].TrimEnd('\r').Trim() != "---")
            throw new InvalidOperationException($"{path}: a marker file must start with a '---' block, for example:\n---\nconfidentiality: confidential\n---");
        return Parse(text, path).Confidential;
    }

    public static (string Body, bool Confidential) Parse(string text, string path)
    {
        var lines = text.Split('\n');
        if (lines[0].TrimEnd('\r').Trim() != "---") return (text, false);

        var close = -1;
        for (var i = 1; i < lines.Length; i++)
            if (lines[i].TrimEnd('\r').Trim() == "---") { close = i; break; }
        if (close < 0)
            throw new InvalidOperationException($"{path}: the front matter block starting with '---' is never closed.");

        bool? confidential = null;
        for (var i = 1; i < close; i++)
        {
            var line = lines[i].TrimEnd('\r').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var colon = line.IndexOf(':');
            if (colon < 0)
                throw new InvalidOperationException($"{path}: front matter line '{line}' is not 'key: value'.");
            if (!line[..colon].Trim().Equals(Key, StringComparison.OrdinalIgnoreCase)) continue;

            if (confidential is not null)
                throw new InvalidOperationException($"{path}: '{Key}' is given more than once.");
            var value = line[(colon + 1)..].Trim();
            confidential = value.ToLowerInvariant() switch
            {
                "confidential" => true,
                "internal" => false,
                _ => throw new InvalidOperationException($"{path}: unknown {Key} value '{value}' (use 'confidential' or 'internal').")
            };
        }

        var body = string.Join('\n', lines[(close + 1)..]).TrimStart('\r', '\n');
        return (body, confidential ?? false);
    }
}
