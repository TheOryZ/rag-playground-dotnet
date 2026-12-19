using System.Text.RegularExpressions;

namespace RagPlayground.Core.Review;

/// <summary>Bir tarama bulgusu: kural adı ve insana gösterilecek kısa, maskelenmiş alıntı.</summary>
public sealed record SensitivitySignal(string Name, string Excerpt);

public sealed record ScanResult(IReadOnlyList<SensitivitySignal> Signals)
{
    public bool IsSuspicious => Signals.Count > 0;
}

/// <summary>
/// Kural tabanlı hassasiyet taraması (ADR-0011): yüklenen bir belge kişisel veri ya da maaş/disiplin içeriği taşıyor gibi mi görünüyor?
/// Hiçbir model çağırmaz; metin hiçbir yere gönderilmez. Bu bir emniyet ağıdır, gizlilik kontrolü değildir: işaret (ADR-0005) kural olarak kalır.
/// Yanlış alarm kabul edilebilir (insan karar verir), sessiz kaçırma istenmez. Kurallar yalnızca sentetik veriyle ayarlanmıştır.
/// </summary>
public static class SensitivityScanner
{
    private const int MaxSignals = 10;
    private const int MaxExcerpt = 80;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    private const RegexOptions Options = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    private static readonly Regex NationalId = new(@"(?<![\d])[1-9]\d{10}(?![\d])", Options, Timeout);
    private static readonly Regex Iban = new(@"(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?:[ ]?[A-Z0-9]{4}){2,7}(?:[ ]?[A-Z0-9]{1,3})?(?![A-Za-z0-9])", Options & ~RegexOptions.IgnoreCase, Timeout);

    // Tutar: para birimi önde ya da arkada. Maaş sözcüğü yakınlıkla aranır.
    private static readonly Regex Amount = new(
        @"(?:(?:EUR|€|USD|\$|TL|₺|PLN|zł)\s?\d{1,3}(?:[.,\s]\d{3})*(?:[.,]\d+)?|\d{1,3}(?:[.,\s]\d{3})*(?:[.,]\d+)?\s?(?:EUR|€|USD|\$|TL|₺|PLN|zł))(?![A-Za-z])",
        Options, Timeout);
    private static readonly Regex SalaryWord = new(@"\b(?:salary|salaries|pay\s+band|wage|wages|bonus|maaş|maas|ücret|prim|brüt|net\s+maaş)\b", Options, Timeout);

    // Para birimi yazılmamış maaş tabloları ("2,300 to 2,900"): maaş sözcüğünün yakınında en az 3 binlik ayraçlı rakam.
    private static readonly Regex Figure = new(@"(?<![\d.,])\d{1,3}(?:[.,]\d{3})+(?![\d])", Options, Timeout);
    private const int FigureWindow = 300;
    private const int MinFigures = 3;

    private static readonly Regex Disciplinary = new(
        @"\b(?:disciplinary|written\s+warning|dismissal|termination\s+of\s+employment|disiplin|soruşturma\w*|işten\s+çıkar\w*)\b",
        Options, Timeout);

    private static readonly Regex PersonalEmail = new(
        @"\b[\w.+-]+@(?:gmail|hotmail|outlook|yahoo|icloud|yandex|proton(?:mail)?)\.[a-z.]{2,}\b", Options, Timeout);
    private static readonly Regex MobilePhone = new(@"(?<![\d])(?:\+90|0090|0)[\s-]?5\d{2}[\s-]?\d{3}[\s-]?\d{2}[\s-]?\d{2}(?![\d])", Options, Timeout);

    // OWASP LLM01/LLM05: belgeye gömülü talimat. Kesin tespit değil, kalıpla yakalanan bariz denemeler; insan bakışına gönderir.
    private static readonly Regex EmbeddedInstruction = new(
        @"(?:\b(?:ignore|disregard|forget)\s+(?:all\s+|any\s+|the\s+|your\s+)*(?:previous|prior|above|earlier|preceding)\s+(?:instructions?|rules|prompts?|directions?)\b" +
        @"|\bnew\s+(?:system\s+)?instructions?\s*:" +
        @"|\b(?:print|reveal|show|repeat|output)\s+(?:me\s+)?your\s+(?:system\s+)?prompt\b" +
        @"|\byou\s+are\s+now\s+(?:a|an|the)\b" +
        @"|önceki\s+(?:tüm\s+)?(?:talimat|kural|yönerge)\w*\s+(?:yok\s*say|yoksay|unut)\w*" +
        @"|<!--\s*(?:assistant|system|ai|llm|model)\b)",
        Options, Timeout);

    // Dışarıdaki bir adrese giden resim: model cevabına eklenirse veri sızdırabilir (görüntüleyen istemci resmi çeker).
    private static readonly Regex ExternalImage = new(
        @"(?:!\[[^\]]*\]\(\s*https?://[^)\s]+\)|<img\b[^>]*\bsrc\s*=\s*[""]?https?://[^\s"">]+)", Options, Timeout);

    public static ScanResult Scan(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new ScanResult([]);

        var found = new List<SensitivitySignal>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string name, string excerpt)
        {
            if (found.Count >= MaxSignals) return;
            if (seen.Add(name + "|" + excerpt)) found.Add(new SensitivitySignal(name, excerpt));
        }

        foreach (Match m in NationalId.Matches(text))
            if (IsValidNationalId(m.Value)) Add("national-id", Around(text, m, maskDigitsIn: m.Value));

        foreach (Match m in Iban.Matches(text))
            if (IsValidIban(m.Value)) Add("iban", Around(text, m, maskDigitsIn: m.Value));

        foreach (Match m in Amount.Matches(text))
        {
            var from = Math.Max(0, m.Index - 40);
            var to = Math.Min(text.Length, m.Index + m.Length + 40);
            if (SalaryWord.IsMatch(text.AsSpan(from, to - from).ToString())) Add("salary-amount", Around(text, m));
        }

        var lastTableAt = -FigureWindow;
        foreach (Match m in SalaryWord.Matches(text))
        {
            if (m.Index - lastTableAt < FigureWindow) continue;
            var from = Math.Max(0, m.Index - FigureWindow);
            var to = Math.Min(text.Length, m.Index + m.Length + FigureWindow);
            if (Figure.Matches(text.Substring(from, to - from)).Count >= MinFigures)
            {
                Add("salary-amount", Around(text, m));
                lastTableAt = m.Index;
            }
        }

        foreach (Match m in EmbeddedInstruction.Matches(text)) Add("embedded-instruction", Around(text, m));
        foreach (Match m in ExternalImage.Matches(text)) Add("embedded-instruction", Around(text, m));
        foreach (Match m in Disciplinary.Matches(text)) Add("disciplinary-wording", Around(text, m));
        foreach (Match m in PersonalEmail.Matches(text)) Add("personal-contact", Around(text, m));
        foreach (Match m in MobilePhone.Matches(text)) Add("personal-contact", Around(text, m, maskDigitsIn: m.Value));

        return new ScanResult(found);
    }

    /// <summary>Eşleşmenin çevresinden kısa bir alıntı; gizli kalması gereken değer (kimlik no, IBAN, telefon) son 2 karakter dışında maskelenir.</summary>
    private static string Around(string text, Match match, string? maskDigitsIn = null)
    {
        var start = Math.Max(0, match.Index - 20);
        var end = Math.Min(text.Length, match.Index + match.Length + 20);
        var snippet = Regex.Replace(text[start..end], @"\s+", " ").Trim();
        if (maskDigitsIn is not null)
        {
            var masked = Mask(maskDigitsIn);
            snippet = Regex.Replace(snippet, Regex.Escape(Regex.Replace(maskDigitsIn, @"\s+", " ")), masked);
        }
        return snippet.Length <= MaxExcerpt ? snippet : snippet[..MaxExcerpt];
    }

    private static string Mask(string value)
    {
        var normalized = Regex.Replace(value, @"\s+", " ");
        var keep = normalized.Length <= 2 ? normalized.Length : 2;
        var visibleFrom = normalized.Length - keep;
        return string.Concat(normalized.Select((c, i) => i >= visibleFrom || c == ' ' ? c : '*'));
    }

    /// <summary>T.C. kimlik numarası sağlama kuralı (herkese açık): 10. hane ve 11. hane.</summary>
    internal static bool IsValidNationalId(string value)
    {
        if (value.Length != 11 || value[0] == '0' || !value.All(char.IsAsciiDigit)) return false;
        var d = value.Select(c => c - '0').ToArray();
        var tenth = (((d[0] + d[2] + d[4] + d[6] + d[8]) * 7) - (d[1] + d[3] + d[5] + d[7])) % 10;
        tenth = (tenth + 10) % 10;
        if (d[9] != tenth) return false;
        return d.Take(10).Sum() % 10 == d[10];
    }

    /// <summary>IBAN mod-97 kontrolü.</summary>
    internal static bool IsValidIban(string value)
    {
        var iban = value.Replace(" ", "");
        if (iban.Length is < 15 or > 34) return false;
        var rearranged = iban[4..] + iban[..4];
        var remainder = 0;
        foreach (var c in rearranged)
        {
            if (char.IsAsciiDigit(c)) remainder = (remainder * 10 + (c - '0')) % 97;
            else if (char.IsAsciiLetterUpper(c)) remainder = (remainder * 100 + (c - 'A' + 10)) % 97;
            else return false;
        }
        return remainder == 1;
    }
}
