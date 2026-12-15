using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RagPlayground.Core.Models;

namespace RagPlayground.Core.Ingestion;

/// <summary>
/// Structure-aware chunker for markdown.
/// 1) Split on headings (the heading path, e.g. "Leave > Carry-over", is stored on each chunk).
/// 2) Inside a section, pack whole paragraphs into chunks of at most <c>maxChars</c> characters.
/// 3) Only a paragraph that is larger than <c>maxChars</c> on its own is split further, on sentence
///    boundaries, and only there consecutive chunks overlap (by whole sentences, up to <c>overlapChars</c>; if no whole
///    sentence fits, by the tail of the last sentence cut at a word boundary).
///    Overlap never crosses a heading or paragraph boundary, where context is already carried by the heading.
/// Known limits: '#' lines inside fenced code blocks are treated as headings; an oversized list or table is
/// re-joined with spaces, not line breaks. Sizes are measured in characters, not tokens.
/// </summary>
public static partial class Chunker
{
    public static IReadOnlyList<Chunk> Split(SourceDocument doc, int maxChars = 800, int overlapChars = 100)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 50);
        ArgumentOutOfRangeException.ThrowIfNegative(overlapChars);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(overlapChars, maxChars / 2);

        var chunks = new List<Chunk>();
        foreach (var (heading, blocks) in ParseSections(doc.Text))
        {
            var buffer = new StringBuilder();

            void FlushBuffer()
            {
                if (buffer.Length == 0) return;
                chunks.Add(MakeChunk(doc, heading, chunks.Count, buffer.ToString()));
                buffer.Clear();
            }

            foreach (var block in blocks)
            {
                if (block.Length > maxChars)
                {
                    FlushBuffer();
                    foreach (var piece in SplitOversized(block, maxChars, overlapChars))
                        chunks.Add(MakeChunk(doc, heading, chunks.Count, piece));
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

    private static Chunk MakeChunk(SourceDocument doc, string heading, int index, string content)
    {
        var text = string.IsNullOrEmpty(heading) ? content : $"{heading}\n{content}";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return new Chunk(doc.RelativePath, doc.Category, heading, index, content, hash);
    }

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
            if (string.IsNullOrWhiteSpace(line))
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
    /// The overlap for the next chunk: trailing whole sentences (up to <paramref name="overlapChars"/>) that still
    /// leave room for the next sentence. When even the last sentence is longer than the limit (common in real prose),
    /// fall back to its tail, cut at a word boundary, so the overlap is never empty and never starts mid-word.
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

    /// <summary>Last resort for a single "sentence" longer than the limit: cut at whitespace, or hard at the limit.</summary>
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
