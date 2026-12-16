namespace RagPlayground.Core.Answering;

/// <summary>
/// Türkçeyi "geri kalan her şeyden" (İngilizce sayılır) ayıran, bilinçli olarak küçük bir sezgisel yöntem. Yalnızca sabit
/// mesajların dilini seçer; modelin yanıt dili zaten sorunun diline göre kendiliğinden belirlenir.
/// Metin Türkçeye özgü bir harf (ı, ğ, ş, İ) ya da ayırt edici bir Türkçe sözcük içeriyorsa Türkçe sayılır
/// (diyakritiksiz yazımlar da dahil, örneğin "kac"). Tek başına ç, ö veya ü yeterli değildir; Almanca, Fransızca ve başka diller de kullanır.
/// Bilinen sınır: Türkçeye özgü harf ya da böyle bir sözcük içermeyen kısa bir Türkçe metin İngilizce sayılır.
/// </summary>
public static class LanguageDetector
{
    private static readonly char[] TurkishLetters = ['ı', 'ğ', 'ş', 'İ', 'Ğ', 'Ş'];

    private static readonly HashSet<string> TurkishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "nedir", "kaç", "kac", "kaçtır", "kactir", "nasıl", "nasil", "hangi", "neden", "nerede",
        "midir", "mıdır", "için", "icin", "kadar", "yüzde", "yuzde"
    };

    public static string Detect(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "en";
        if (text.IndexOfAny(TurkishLetters) >= 0) return "tr";

        var word = new System.Text.StringBuilder();
        foreach (var c in text.Append(' '))
        {
            if (char.IsLetter(c)) { word.Append(c); continue; }
            if (word.Length > 0 && TurkishWords.Contains(word.ToString())) return "tr";
            word.Clear();
        }
        return "en";
    }
}
