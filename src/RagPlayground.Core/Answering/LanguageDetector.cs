namespace RagPlayground.Core.Answering;

/// <summary>
/// A deliberately small heuristic that tells Turkish from "everything else" (treated as English). It only chooses the
/// language of fixed messages; the model answers in the language of the question by itself.
/// Turkish if the text contains a letter that is specific to Turkish (ı, ğ, ş, İ), or a distinctive Turkish word
/// (also without diacritics, for example "kac"). A lone ç, ö or ü is not enough because German, French and others use them.
/// Known limit: a short Turkish text with neither a specific letter nor such a word is treated as English.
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
