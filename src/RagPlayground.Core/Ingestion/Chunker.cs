using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RagPlayground.Core.Models;

namespace RagPlayground.Core.Ingestion;

/// <summary>
/// Markdown için yapıya duyarlı parçalayıcı.
/// 1) Başlıklara göre böler (başlık yolu, örneğin "Leave > Carry-over", her parçada saklanır).
/// 2) Bir bölüm içinde bütün paragrafları en fazla <c>maxChars</c> karakterlik parçalar halinde birleştirir.
/// 3) Yalnızca tek başına <c>maxChars</c>'tan büyük bir paragraf cümle sınırlarında ayrıca bölünür ve yalnızca orada ardışık
///    parçalar örtüşür (bütün cümlelerle, en çok <c>overlapChars</c> kadar; hiçbir tam cümle sığmazsa son cümlenin
///    kuyruğuyla, kelime sınırından kesilerek).
///    Örtüşme hiçbir zaman başlık veya paragraf sınırını aşmaz; oralarda bağlamı zaten başlık taşır.
/// 0) "**Soru?** cevap" biçimindeki SSS girdisi (kalın, soru işaretiyle biten bir cümleyle başlayan paragraf) her zaman kendi parçasıdır;
///    komşu paragraflarla birleştirilmez, böylece her parça tek bir konuyu taşır ve arama o konuyu bulabilir.
/// Bilinen sınırlar: kod bloklarındaki '#' satırları başlık sayılır; çok büyük bir liste veya tablo
/// satır sonları yerine boşlukla yeniden birleştirilir. Boyutlar token değil karakterle ölçülür.
/// </summary>
public static partial class Chunker
{
    public static IReadOnlyList<Chunk> Split(SourceDocument doc, int maxChars = 800, int overlapChars = 100)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 50);
        ArgumentOutOfRangeException.ThrowIfNegative(overlapChars);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(overlapChars, maxChars / 2);

        var chunks = new List<Chunk>();
        int? page = null;
        foreach (var (heading, blocks) in ParseSections(doc.Text))
        {
            var buffer = new StringBuilder();

            void FlushBuffer()
            {
                if (buffer.Length == 0) return;
                chunks.Add(MakeChunk(doc, heading, chunks.Count, buffer.ToString(), page));
                buffer.Clear();
            }

            foreach (var block in blocks)
            {
                if (block[0] == PageMarker)
                {
                    // A chunk never spans two pages: close the open one, then switch the page.
                    FlushBuffer();
                    page = int.Parse(block[1..], System.Globalization.CultureInfo.InvariantCulture);
                    continue;
                }
                if (IsQuestionEntry(block) && block.Length <= maxChars)
                {
                    // An FAQ entry is one self-contained fact: it never shares a chunk with its neighbours.
                    FlushBuffer();
                    buffer.Append(block);
                    FlushBuffer();
                }
                else if (block.Length > maxChars)
                {
                    FlushBuffer();
                    foreach (var piece in SplitOversized(block, maxChars, overlapChars))
                        chunks.Add(MakeChunk(doc, heading, chunks.Count, piece, page));
                }
                else if (buffer.Length > 0 && buffer.Length + 2 + block.Length > maxChars)
                {
                    FlushBuffer();
                    buffer.Append(block);
                }
                else
                {
                    if (buffer.Length > 0) buffer.Append("\n\n");
                    buffer.Append(block);
                }
            }
            FlushBuffer();
        }
        return chunks;
    }

    /// <summary>
    /// Sayfalı belgelerde (PDF) çıkarıcı her sayfanın metninden önce tek başına bir satıra "\f&lt;sayfa&gt;" yazar (ADR-0009).
    /// Bu satır içerik değildir: yalnızca o noktadan sonraki parçaların sayfasını belirler.
    /// </summary>
    private const char PageMarker = '\f';

    private static Chunk MakeChunk(SourceDocument doc, string heading, int index, string content, int? page)
    {
        var text = string.IsNullOrEmpty(heading) ? content : $"{heading}\n{content}";
        // The marker is part of the hash, so changing only a document's confidentiality stores its chunks again.
        // Internal chunks hash exactly as before, so existing rows are not embedded again.
        // The page is part of the hash for the same reason (only when there is one, so markdown hashes stay as they were).
        var hashed = text + (doc.Confidential ? "\n\u0001confidential" : "") + (page is null ? "" : $"\n\u0002page{page}");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(hashed)));
        return new Chunk(doc.RelativePath, doc.Category, heading, index, content, hash, doc.Confidential, page);
    }

    private static bool IsQuestionEntry(string block) => QuestionEntry().IsMatch(block);

    // "**Question text?** answer": a paragraph that starts with a bold sentence ending in a question mark.
    [GeneratedRegex(@"^\*\*[^*\n]+\?\*\*")]
    private static partial Regex QuestionEntry();

    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*\s*$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"(?<=[.!?])\s+|\n")]
    private static partial Regex SentenceBoundary();

    private static List<(string Heading, List<string> Blocks)> ParseSections(string text)
    {
        var sections = new List<(string, List<string>)>();
        var path = new List<(int Level, string Title)>();
        var heading = "";
        var lines = new List<string>();

        void Flush()
        {
            var blocks = ToBlocks(lines);
            if (blocks.Count > 0) sections.Add((heading, blocks));
            lines.Clear();
        }

        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            var match = HeadingRegex().Match(line);
            if (!match.Success) { lines.Add(line); continue; }

            Flush();
            var level = match.Groups[1].Length;
            path.RemoveAll(h => h.Level >= level);
            path.Add((level, match.Groups[2].Value));
            heading = string.Join(" > ", path.Select(h => h.Title));
        }
        Flush();
        return sections;
    }

    private static List<string> ToBlocks(List<string> lines)
    {
        var blocks = new List<string>();
        var current = new List<string>();
        foreach (var line in lines.Append(""))
        {
            if (line.Length > 0 && line[0] == PageMarker)
            {
                if (current.Count > 0) blocks.Add(string.Join("\n", current).Trim());
                current.Clear();
                blocks.Add(PageMarker + line[1..].Trim());   // not Trim(): a form feed counts as whitespace
            }
            else if (string.IsNullOrWhiteSpace(line))
            {
                if (current.Count > 0) blocks.Add(string.Join("\n", current).Trim());
                current.Clear();
            }
            else current.Add(line.TrimEnd());
        }
        return blocks;
    }

    private static IEnumerable<string> SplitOversized(string block, int maxChars, int overlapChars)
    {
        var sentences = SentenceBoundary().Split(block)
            .Select(s => s.Trim()).Where(s => s.Length > 0)
            .SelectMany(s => HardSplit(s, maxChars))
            .ToList();

        var current = new List<string>();
        foreach (var sentence in sentences)
        {
            if (current.Count > 0 && JoinedLength(current) + 1 + sentence.Length > maxChars)
            {
                yield return string.Join(" ", current);
                current = Carry(current, sentence.Length, maxChars, overlapChars);
            }
            current.Add(sentence);
        }
        if (current.Count > 0) yield return string.Join(" ", current);
    }

    /// <summary>
    /// Sonraki parça için örtüşme: sondaki bütün cümleler (en çok <paramref name="overlapChars"/> kadar); bir sonraki cümleye
    /// de yer kalmalıdır. Son cümle bile sınırdan uzunsa (gerçek metinde yaygın), kuyruğu kelime sınırından kesilerek
    /// kullanılır; böylece örtüşme hiçbir zaman boş kalmaz ve kelimenin ortasından başlamaz.
    /// </summary>
    private static List<string> Carry(List<string> previous, int nextLength, int maxChars, int overlapChars)
    {
        var carry = new List<string>();
        if (overlapChars == 0) return carry;

        for (var i = previous.Count - 1; i >= 0; i--)
        {
            var candidate = carry.Prepend(previous[i]).ToList();
            if (JoinedLength(candidate) > overlapChars || JoinedLength(candidate) + 1 + nextLength > maxChars) break;
            carry = candidate;
        }
        if (carry.Count > 0) return carry;

        var last = previous[^1];
        var space = last.IndexOf(' ', Math.Max(0, last.Length - overlapChars));
        if (space < 0) return carry;
        var tail = last[(space + 1)..];
        if (tail.Length > 0 && tail.Length + 1 + nextLength <= maxChars) carry.Add(tail);
        return carry;
    }

    private static int JoinedLength(List<string> parts) => parts.Sum(p => p.Length) + Math.Max(0, parts.Count - 1);

    /// <summary>Sınırdan uzun tek bir "cümle" için son çare: boşlukta, yoksa sınırda sert kesme.</summary>
    private static IEnumerable<string> HardSplit(string text, int maxChars)
    {
        while (text.Length > maxChars)
        {
            var cut = text.LastIndexOf(' ', maxChars);
            if (cut <= 0) cut = maxChars;
            yield return text[..cut].TrimEnd();
            text = text[cut..].TrimStart();
        }
        if (text.Length > 0) yield return text;
    }
}
