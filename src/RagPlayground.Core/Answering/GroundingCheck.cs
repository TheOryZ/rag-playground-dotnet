using System.Globalization;
using System.Text.RegularExpressions;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Answering;

/// <param name="Supported">Cevaptaki her değer belgelerde (veya soruda) geçiyor.</param>
/// <param name="UnsupportedValues">Desteklenmeyen değerler, cevaptaki yazımıyla ve sırasıyla.</param>
public sealed record GroundingResult(bool Supported, IReadOnlyList<string> UnsupportedValues);

/// <summary>
/// Cevabın getirilen parçalarca desteklenip desteklenmediği için ilk, modelsiz kontrol (ADR-0006, yöntem A).
/// Cevaptaki sayı, tutar, yüzde ve saatlerin her biri modelin GÖRDÜĞÜ parçalarda (başlık dahil) veya soruda geçmeli.
/// Biçim farkları eşdeğer sayılır: "31,5" = "31.5", "100,000" = "100.000", "%7,5" = "7.5%", "08:00" = "8:00".
/// Belgede veya soruda YAZIYLA yazılmış sayı ("four", "twenty-four", "dört") rakamını destekler (model "dört saat"i "4 saat" diye yazar);
/// cevaptaki yazılı sayılar ise değer sayılmaz. Satır başındaki liste numaraları ("1.", "2)") da değer sayılmaz.
/// Türkçe sayı sözcükleri yalnızca Türkçe görünen metinde okunur ("on" İngilizcede edattır).
/// Bilinen sınır: parçalarda bulunan ama yanlış seçilmiş bir değeri yakalayamaz; yeni hesaplanmış bir sayıyı (toplam) desteksiz sayar.
/// Saf mantık: G/Ç yok, <see cref="Routing.ModelRouter"/> gibi.
/// </summary>
public static partial class GroundingCheck
{
    public static GroundingResult Verify(string answer, string question, IReadOnlyList<RetrievedChunk> seenChunks)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        void Learn(string text)
        {
            foreach (var token in Values(text)) known.Add(Canonical(token));
            foreach (var number in WordNumbers(text)) known.Add(number.ToString(CultureInfo.InvariantCulture));
        }
        Learn(question);
        foreach (var hit in seenChunks) Learn(hit.Chunk.Heading + "\n" + hit.Chunk.Content);

        var unsupported = new List<string>();
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in Values(ListMarker().Replace(answer, "")))
        {
            var canonical = Canonical(token);
            if (!known.Contains(canonical) && reported.Add(canonical)) unsupported.Add(token);
        }
        return new GroundingResult(unsupported.Count == 0, unsupported);
    }

    // A time (HH:MM) is matched first so that "22:00" is one value, not "22" and "00".
    [GeneratedRegex(@"\d{1,2}:\d{2}|\d+(?:[.,]\d+)*")]
    private static partial Regex ValueRegex();

    [GeneratedRegex(@"(?m)^[ \t]*\d+[.)][ \t]+")]
    private static partial Regex ListMarker();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex WordRegex();

    private static readonly Dictionary<string, int> EnglishUnits = new()
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9,
        ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16,
        ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19
    };

    private static readonly Dictionary<string, int> EnglishTens = new()
    {
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90
    };

    private static readonly Dictionary<string, int> TurkishUnits = new()
    {
        ["sıfır"] = 0, ["bir"] = 1, ["iki"] = 2, ["üç"] = 3, ["dört"] = 4, ["beş"] = 5, ["altı"] = 6, ["yedi"] = 7, ["sekiz"] = 8, ["dokuz"] = 9
    };

    private static readonly Dictionary<string, int> TurkishTens = new()
    {
        ["yirmi"] = 20, ["otuz"] = 30, ["kırk"] = 40, ["elli"] = 50, ["altmış"] = 60, ["yetmiş"] = 70, ["seksen"] = 80, ["doksan"] = 90
    };

    /// <summary>Yazıyla yazılmış sayılar (0-99): "four", "twenty-four", "dört", "yirmi dört", "on iki".</summary>
    private static IEnumerable<int> WordNumbers(string text)
    {
        var turkish = LanguageDetector.Detect(text) == "tr";   // only for "on": in English it is a preposition
        var words = WordRegex().Matches(text);

        int? Unit(string word) => Lookup(EnglishUnits, word) ?? Lookup(TurkishUnits, word);
        int? Tens(string word) => Lookup(EnglishTens, word) ?? Lookup(TurkishTens, word) ?? (turkish && word == "on" ? 10 : null);

        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i].Value.ToLowerInvariant();
            if (Tens(word) is { } tens)
            {
                var gap = i + 1 < words.Count ? words[i + 1].Index - (words[i].Index + words[i].Length) : -1;
                if (gap == 1 && text[words[i].Index + words[i].Length] is ' ' or '-'
                    && Unit(words[i + 1].Value.ToLowerInvariant()) is { } next and >= 1 and <= 9)
                {
                    yield return tens + next;
                    i++;
                }
                else yield return tens;
            }
            else if (Unit(word) is { } unit) yield return unit;
        }
    }

    private static int? Lookup(Dictionary<string, int> table, string word) => table.TryGetValue(word, out var value) ? value : null;

    private static IEnumerable<string> Values(string text) => ValueRegex().Matches(text).Select(m => m.Value);

    private static string Canonical(string token)
    {
        if (token.Contains(':'))
        {
            var parts = token.Split(':');
            return $"{int.Parse(parts[0], CultureInfo.InvariantCulture)}:{parts[1]}";
        }

        var hasDot = token.Contains('.');
        var hasComma = token.Contains(',');
        string integer, fraction = "";
        if (hasDot && hasComma)
        {
            // The separator that comes last is the decimal one; the other is a thousands separator.
            var decimalAt = Math.Max(token.LastIndexOf('.'), token.LastIndexOf(','));
            integer = token[..decimalAt].Replace(".", "").Replace(",", "");
            fraction = token[(decimalAt + 1)..];
        }
        else if (hasDot || hasComma)
        {
            var separator = hasDot ? '.' : ',';
            var parts = token.Split(separator);
            // Several separators ("1,000,000") or exactly three digits after one separator after 1-3 non-zero digits
            // ("100,000", "31.500") are thousands separators; anything else ("7,5", "0,500", "12.25") is a decimal point.
            var thousands = parts.Length > 2 || (parts[1].Length == 3 && parts[0].Length is >= 1 and <= 3 && parts[0] != "0");
            if (thousands) integer = string.Concat(parts);
            else { integer = parts[0]; fraction = parts[1]; }
        }
        else integer = token;

        integer = integer.TrimStart('0');
        if (integer.Length == 0) integer = "0";
        fraction = fraction.TrimEnd('0');
        return fraction.Length == 0 ? integer : $"{integer}.{fraction}";
    }
}
