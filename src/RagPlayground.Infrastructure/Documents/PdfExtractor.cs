using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RagPlayground.Core.Ingestion;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;

namespace RagPlayground.Infrastructure.Documents;

/// <summary>
/// Metin katmanı olan PDF'ten markdown'a benzer metin çıkarır (ADR-0009). Çıktıda her sayfanın metninden önce tek başına
/// "\f&lt;sayfa&gt;" satırı bulunur; <see cref="Chunker"/> bunu sayfa numarası olarak kullanır ve bir parçayı iki sayfaya yaymaz.
/// Yöntem sezgiseldir (PDF'te başlık, paragraf, sütun kavramı yoktur):
/// bloklar ve okuma sırası PdfPig'in sayfa çözümlemesinden gelir (iki sütun: önce sol, sonra sağ);
/// gövde yazı boyutu en sık kullanılan boyuttur; ondan belirgin büyük (≥ %15) kısa bloklar başlık olur (en büyük boyut en üst düzey),
/// gövde boyutunda ama tamamen kalın kısa tek satırlar en alt düzey başlık olur;
/// satır sonu tireleri birleştirilir; sayfa kenar bandındaki sayfa numaraları ve sayfaların yarısında tekrar eden üst/alt bilgi atılır;
/// sayfa sonunda yarım kalan cümle bir sonraki sayfanın ilk bloğuyla birleştirilir (ilk sayfaya yazılır).
/// Güvenlik: sayfa dışındaki ve 2 punto altındaki metin atlanır; kontrol ve biçim karakterleri (sayfa işaretini taklit eden "\f" dahil) temizlenir;
/// boyut ve sayfa sınırı vardır; PDF içindeki betikler çalıştırılmaz (PdfPig yalnızca okur).
/// Tablo: aynı satırda yan yana duran kısa hücreler, art arda en az iki satırsa markdown tablosuna çevrilir (tahmin; ilk satır başlık).
/// Bilinen sınırlar: birleşik hücreli, çok satırlı hücreli veya çizgisiz karmaşık tablolar doğru kurtarılmaz; taranmış PDF'te metin yoktur (hata verir, OCR yok);
/// karışık belgedeki yalnızca-resim sayfaları sessizce atlanır; beyaz zemin üstüne beyaz yazılmış metin ayırt edilmez.
/// </summary>
public sealed partial class PdfExtractor(long maxBytes = 50L * 1024 * 1024, int maxPages = 500) : IDocumentExtractor
{
    private const double MinFontSize = 2.0;
    private const double MarginBand = 0.08;
    private const double HeadingRatio = 1.15;

    public string Extension => ".pdf";

    private sealed record Block(string Text, double Size, bool Bold, double CenterY, int Lines, bool IsTable = false);

    private sealed record Item(int Level, string Text, bool IsTable = false);

    public string Extract(string path)
    {
        var size = new FileInfo(path).Length;
        if (size > maxBytes)
            throw new InvalidOperationException($"the file is {size / (1024 * 1024)} MB, larger than the {maxBytes / (1024 * 1024)} MB limit");

        using var document = PdfDocument.Open(path, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        if (document.NumberOfPages > maxPages)
            throw new InvalidOperationException($"the file has {document.NumberOfPages} pages, more than the limit of {maxPages} pages");

        var pages = new List<(int Number, double Height, List<Block> Blocks)>();
        foreach (var page in document.GetPages())
            pages.Add((page.Number, page.Height, ReadBlocks(page)));

        DropRunningHeadersAndFooters(pages);
        var all = pages.SelectMany(p => p.Blocks).ToList();
        if (all.Count == 0)
            throw new InvalidOperationException("the PDF has no readable text layer (a scanned or image-only PDF); OCR is not supported");

        var items = Classify(pages);
        JoinSentencesCutByPageBreaks(items);

        var output = new List<string>();
        foreach (var (number, content) in items.Where(p => p.Content.Count > 0))
        {
            output.Add("\f" + number.ToString(CultureInfo.InvariantCulture));
            output.AddRange(content.Select(Render));
        }
        return string.Join("\n\n", output);
    }

    /// <summary>Kontrol ve biçim karakterlerini atar, boşlukları sadeleştirir. Sayfa işaretini ("\f") metinden taklit etmek mümkün olmasın diye kamuya açık ve test edilir.</summary>
    public static string CleanText(string raw)
    {
        var text = new StringBuilder(raw.Length);
        foreach (var c in raw)
        {
            if (char.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;   // soft hyphen, zero-width, bidi overrides
            text.Append(char.IsControl(c) ? ' ' : c);
        }
        return Spaces().Replace(text.ToString(), " ").Trim();
    }

    // ---- reading a page

    private static List<Block> ReadBlocks(Page page)
    {
        var words = page.GetWords()
            .Where(w => w.BoundingBox.Centroid.X >= 0 && w.BoundingBox.Centroid.X <= page.Width
                        && w.BoundingBox.Centroid.Y >= 0 && w.BoundingBox.Centroid.Y <= page.Height
                        && w.Letters.Count > 0 && w.Letters.Average(l => l.PointSize) >= MinFontSize)
            .ToList();
        if (words.Count == 0) return [];

        var (remaining, tables) = ExtractTables(words);
        var blocks = remaining.Count == 0 ? [] : DocstrumBoundingBoxes.Instance.GetBlocks(remaining);
        var result = new List<Block>();
        foreach (var block in UnsupervisedReadingOrderDetector.Instance.Get(blocks))
            foreach (var run in SplitByStyle(block.TextLines))
            {
                var text = CleanText(JoinLines(run.Select(l => l.Text)));
                var letters = run.SelectMany(l => l.Words).SelectMany(w => w.Letters).ToList();
                if (text.Length == 0 || letters.Count == 0) continue;
                result.Add(new Block(text, letters.Average(l => l.PointSize), IsBold(letters), run.Average(l => l.BoundingBox.Centroid.Y), run.Count));
            }

        // A table goes where its top is in the reading order: before the first block that lies below it.
        foreach (var table in tables)
        {
            var at = result.FindIndex(b => b.CenterY < table.Top);
            result.Insert(at < 0 ? result.Count : at, table.Block);
        }
        return result;
    }

    /// <summary>
    /// Sayfa çözümleyici yakın duran bir başlığı ve gövdeyi tek bloğa koyabilir; yazı boyutu veya kalınlığı değişen yerde bloğu böler,
    /// böylece başlık kendi bloğu olur.
    /// </summary>
    private static List<List<TextLine>> SplitByStyle(IReadOnlyList<TextLine> lines)
    {
        var runs = new List<List<TextLine>>();
        double? previousSize = null;
        var previousBold = false;
        foreach (var line in lines)
        {
            var letters = line.Words.SelectMany(w => w.Letters).ToList();
            if (letters.Count == 0) continue;
            var size = letters.Average(l => l.PointSize);
            var bold = IsBold(letters);
            if (runs.Count == 0 || Math.Abs(size - previousSize!.Value) > 0.1 * previousSize.Value || bold != previousBold)
                runs.Add([]);
            runs[^1].Add(line);
            previousSize = size;
            previousBold = bold;
        }
        return runs;
    }

    private static bool IsBold(List<Letter> letters) =>
        letters.Count(l => l.FontName?.Contains("Bold", StringComparison.OrdinalIgnoreCase) == true) > 0.8 * letters.Count;

    /// <summary>Satırları boşlukla birleştirir; tireyle biten satırın ardından küçük harfle başlayan satır gelirse tireyi atıp bitiştirir.</summary>
    private static string JoinLines(IEnumerable<string> lines)
    {
        var joined = new StringBuilder();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (joined.Length > 0)
            {
                var endsWithHyphen = joined.Length > 1 && joined[^1] == '-' && char.IsLetter(joined[^2]);
                if (endsWithHyphen && char.IsLower(line[0])) joined.Length--;
                else joined.Append(' ');
            }
            joined.Append(line);
        }
        return joined.ToString();
    }

    // ---- running headers and footers

    private static void DropRunningHeadersAndFooters(List<(int Number, double Height, List<Block> Blocks)> pages)
    {
        static bool InMargin(Block b, double height) => b.CenterY > height * (1 - MarginBand) || b.CenterY < height * MarginBand;
        static string Key(string text) => Spaces().Replace(Digits().Replace(text.ToLowerInvariant(), "#"), " ").Trim();

        var pagesPerKey = pages
            .SelectMany(p => p.Blocks.Where(b => InMargin(b, p.Height)).Select(b => (Key: Key(b.Text), p.Number)).Distinct())
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.Count());
        var repeated = Math.Max(2, (int)Math.Ceiling(pages.Count / 2.0));

        foreach (var (_, height, blocks) in pages)
            blocks.RemoveAll(b => !b.IsTable && InMargin(b, height) && (PageNumber().IsMatch(b.Text) || pagesPerKey[Key(b.Text)] >= repeated));
    }

    // ---- structure

    private static List<(int Number, List<Item> Content)> Classify(List<(int Number, double Height, List<Block> Blocks)> pages)
    {
        var all = pages.SelectMany(p => p.Blocks).ToList();
        var chars = all.GroupBy(b => Round(b.Size)).ToDictionary(g => g.Key, g => g.Sum(b => b.Text.Length));
        var body = chars.MaxBy(kv => kv.Value).Key;
        var boldShare = (double)all.Where(b => b.Bold).Sum(b => b.Text.Length) / all.Sum(b => b.Text.Length);

        bool Candidate(Block b) => b.Lines <= 3 && b.Text.Length <= 150;
        var headingSizes = all.Where(b => Candidate(b) && b.Size >= body * HeadingRatio).Select(b => Round(b.Size)).Distinct().OrderDescending().ToList();

        int LevelOf(Block b)
        {
            if (Candidate(b) && b.Size >= body * HeadingRatio) return Math.Min(6, headingSizes.IndexOf(Round(b.Size)) + 1);
            // Bold at body size: only when bold is the exception (a bold document would make every block a heading).
            if (b.Bold && boldShare < 0.3 && b.Lines == 1 && b.Text.Length <= 80) return Math.Min(6, headingSizes.Count + 1);
            return 0;
        }

        return pages.Select(p => (p.Number, p.Blocks.Select(b => new Item(b.IsTable ? 0 : LevelOf(b), b.Text, b.IsTable)).ToList())).ToList();
    }

    // ---- tables (geometry of words, not blocks: page analysis merges tightly spaced columns into one block)

    /// <summary>Hücre ayıran boşluk (yazı boyutunun katı): normal kelime boşluğu ~0,3 em, tipik tablo dolgusu ≥ ~1 em.</summary>
    private const double CellGapEm = 0.9;

    private sealed record Cell(string Text, double Left, double Right);

    private sealed record Row(List<Word> Words, List<Cell> Cells, double Y, double Size);

    /// <summary>
    /// Kelimeleri satırlara, satırları geniş boşluklara göre hücrelere böler; hücre sütunları (sol veya sağ kenar) hizalı, art arda en az iki
    /// satır (her biri en az iki kısa hücreli) bir tablodur ve markdown tablosuna çevrilir (ilk satır başlık). Hücre sınırları PDF'te yoktur:
    /// bu bir tahmindir. Uzun hücreli satırlar (iki sütunlu düz metin) tablo sayılmaz.
    /// </summary>
    private static (List<Word> Remaining, List<(double Top, Block Block)> Tables) ExtractTables(List<Word> words)
    {
        const int MaxCellChars = 50;
        const double MaxAverageCellChars = 32;

        var rows = GroupRows(words);
        var tables = new List<(double, Block)>();
        var inTable = new HashSet<Word>();

        for (var i = 0; i < rows.Count;)
        {
            if (!IsTableRow(rows[i], MaxCellChars)) { i++; continue; }
            var j = i;
            while (j + 1 < rows.Count && IsTableRow(rows[j + 1], MaxCellChars)
                   && rows[j].Y - rows[j + 1].Y <= 2.2 * rows[j].Size && Aligned(rows[j], rows[j + 1]))
                j++;

            var run = rows.GetRange(i, j - i + 1);
            if (run.Count >= 2 && run.SelectMany(r => r.Cells).Average(c => c.Text.Length) <= MaxAverageCellChars)
            {
                var lines = run.Select(r => "| " + string.Join(" | ", r.Cells.Select(c => CleanText(c.Text).Replace("|", "\\|"))) + " |").ToList();
                lines.Insert(1, "| " + string.Join(" | ", run[0].Cells.Select(_ => "---")) + " |");
                var size = run.Average(r => r.Size);
                tables.Add((run[0].Y, new Block(string.Join("\n", lines), size, false, run[0].Y, run.Count, IsTable: true)));
                foreach (var word in run.SelectMany(r => r.Words)) inTable.Add(word);
            }
            i = j + 1;
        }
        return (words.Where(w => !inTable.Contains(w)).ToList(), tables.Select(t => (t.Item1, t.Item2)).ToList());
    }

    private static List<Row> GroupRows(List<Word> words)
    {
        var rows = new List<Row>();
        foreach (var word in words.OrderByDescending(w => w.BoundingBox.Centroid.Y).ThenBy(w => w.BoundingBox.Left))
        {
            var size = word.Letters.Average(l => l.PointSize);
            var y = word.BoundingBox.Centroid.Y;
            if (rows.Count > 0 && Math.Abs(rows[^1].Y - y) <= 0.5 * size) rows[^1].Words.Add(word);
            else rows.Add(new Row([word], [], y, size));
        }

        return rows.Select(r =>
        {
            var ordered = r.Words.OrderBy(w => w.BoundingBox.Left).ToList();
            var cells = new List<List<Word>> { new() { ordered[0] } };
            foreach (var word in ordered.Skip(1))
            {
                var gap = word.BoundingBox.Left - cells[^1][^1].BoundingBox.Right;
                if (gap > CellGapEm * r.Size) cells.Add([word]); else cells[^1].Add(word);
            }
            return new Row(ordered, cells.Select(c => new Cell(string.Join(" ", c.Select(w => w.Text)), c[0].BoundingBox.Left, c[^1].BoundingBox.Right)).ToList(), r.Y, r.Size);
        }).ToList();
    }

    private static bool IsTableRow(Row row, int maxCellChars) => row.Cells.Count >= 2 && row.Cells.All(c => c.Text.Length <= maxCellChars);

    /// <summary>İki satırın ilk iki sütunu aynı hizada mı (sol kenar veya sağ kenar; sağa yaslı sayı sütunları için).</summary>
    private static bool Aligned(Row a, Row b)
    {
        var tolerance = 0.6 * a.Size;
        for (var k = 0; k < Math.Min(2, Math.Min(a.Cells.Count, b.Cells.Count)); k++)
        {
            var sameLeft = Math.Abs(a.Cells[k].Left - b.Cells[k].Left) <= tolerance;
            var sameRight = Math.Abs(a.Cells[k].Right - b.Cells[k].Right) <= tolerance;
            if (!sameLeft && !sameRight) return false;
        }
        return true;
    }

    private static void JoinSentencesCutByPageBreaks(List<(int Number, List<Item> Content)> pages)
    {
        for (var i = 0; i < pages.Count; i++)
        {
            if (pages[i].Content.Count == 0 || pages[i].Content[^1] is not { Level: 0, IsTable: false }) continue;
            var next = pages.Skip(i + 1).FirstOrDefault(p => p.Content.Count > 0);
            if (next.Content is null || next.Content[0] is not { Level: 0, IsTable: false }) continue;

            var last = pages[i].Content[^1];
            var first = next.Content[0];
            if (EndsSentence(last.Text) || char.IsUpper(first.Text[0])) continue;

            pages[i].Content[^1] = last with { Text = last.Text + " " + first.Text };
            next.Content.RemoveAt(0);
        }
    }

    private static bool EndsSentence(string text) => ".!?:;\"”’)".Contains(text[^1]);

    private static string Render(Item item) =>
        item.Level > 0 ? new string('#', item.Level) + " " + item.Text
        : !item.IsTable && item.Text[0] == '#' ? "\\" + item.Text   // a paragraph that starts with '#' must not be read as a heading
        : item.Text;

    private static double Round(double size) => Math.Round(size * 2, MidpointRounding.AwayFromZero) / 2;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"^\s*[-–]?\s*(page|sayfa|p\.|s\.)?\s*\d+(\s*(of|/|von|\-)\s*\d+)?\s*[-–]?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumber();
}
