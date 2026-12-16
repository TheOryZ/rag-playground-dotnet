using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using RagPlayground.Core.Ingestion;

namespace RagPlayground.Infrastructure.Documents;

/// <summary>
/// Word (.docx) belgesinden markdown'a benzer metin çıkarır (ADR-0008): başlık stilleri "#", liste öğeleri "-", tablolar "|" olur;
/// böylece <see cref="Chunker"/> başlık yolunu ve tabloları markdown'daki gibi kullanır.
/// Başlık, stilin DOSYADAKİ yerleşik adından ("heading 1", "title") anlaşılır, stil kimliğinden değil: Türkçe Word'de kimlik "Balk1"
/// olabilir ama yerleşik ad aynı kalır. Bir stil başlık stilini temel alıyorsa o da başlıktır.
/// Okunmayanlar: üst/alt bilgi, dipnot, yorum, görseller ve grafikler; GİZLİ metin ve izlenen değişikliklerde SİLİNMİŞ metin atlanır, eklenen metin alınır. Dosya salt okunur açılır, makro çalışmaz (.docm desteklenmez). Boyut sınırı vardır (güvenilmeyen zip).
/// </summary>
public sealed partial class DocxExtractor(long maxBytes = 25L * 1024 * 1024) : IDocumentExtractor
{
    public string Extension => ".docx";

    public string Extract(string path)
    {
        var size = new FileInfo(path).Length;
        if (size > maxBytes)
            throw new InvalidOperationException($"the file is {size / (1024 * 1024)} MB, larger than the {maxBytes / (1024 * 1024)} MB limit");

        using var document = WordprocessingDocument.Open(path, isEditable: false);
        var body = document.MainDocumentPart?.Document?.Body
            ?? throw new InvalidOperationException("the file has no document body");
        var styles = (document.MainDocumentPart!.StyleDefinitionsPart?.Styles?.Elements<Style>() ?? [])
            .Where(s => s.StyleId?.Value is not null)
            .ToDictionary(s => s.StyleId!.Value!, s => (Name: s.StyleName?.Val?.Value ?? "", BasedOn: s.BasedOn?.Val?.Value));

        var blocks = new List<string>();
        var lastWasList = false;
        Walk(body);
        return string.Join("\n\n", blocks);

        void Walk(OpenXmlElement container)
        {
            foreach (var element in container.ChildElements)
            {
                switch (element)
                {
                    case Paragraph paragraph:
                        Handle(paragraph);
                        break;
                    case Table table:
                        var markdown = TableToMarkdown(table);
                        if (markdown.Length > 0) { blocks.Add(markdown); lastWasList = false; }
                        break;
                    case SdtBlock { SdtContentBlock: { } content }:
                        Walk(content);
                        break;
                }
            }
        }

        void Handle(Paragraph paragraph)
        {
            var text = TextOf(paragraph);
            if (text.Length == 0) return;

            var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
            if (HeadingLevel(styleId, styles) is { } level)
            {
                blocks.Add(new string('#', level) + " " + text);
                lastWasList = false;
                return;
            }

            var numbering = paragraph.ParagraphProperties?.NumberingProperties;
            if (numbering is not null || IsListStyle(styleId, styles))
            {
                var indent = new string(' ', 2 * Math.Max(0, numbering?.NumberingLevelReference?.Val?.Value ?? 0));
                var item = $"{indent}- {text}";
                if (lastWasList) blocks[^1] += "\n" + item; else blocks.Add(item);
                lastWasList = true;
                return;
            }

            blocks.Add(text);
            lastWasList = false;
        }
    }

    private static string TableToMarkdown(Table table)
    {
        var rows = table.Elements<TableRow>()
            .Select(row => row.Elements<TableCell>().Select(cell => TextOf(cell).Replace("|", "\\|")).ToList())
            .Where(cells => cells.Count > 0)
            .ToList();
        if (rows.Count == 0) return "";

        var lines = new List<string> { Row(rows[0]), Row(rows[0].Select(_ => "---").ToList()) };
        lines.AddRange(rows.Skip(1).Select(Row));
        return string.Join("\n", lines);

        static string Row(List<string> cells) => "| " + string.Join(" | ", cells) + " |";
    }

    /// <summary>Metin, sekme ve satır sonu (boşluk olarak); silinmiş izlenen metin (<c>w:delText</c>) hiç alınmaz.</summary>
    private static string TextOf(OpenXmlElement element)
    {
        var text = new StringBuilder();
        foreach (var node in element.Descendants())
        {
            switch (node)
            {
                case Text t when !IsHidden(t): text.Append(t.Text); break;
                case TabChar: case Break: case CarriageReturn: text.Append(' '); break;
                case Paragraph when text.Length > 0 && text[^1] != ' ' && element is TableCell: text.Append(' '); break;
            }
        }
        return Spaces().Replace(text.ToString(), " ").Trim();
    }

    /// <summary>Gizli (<c>w:vanish</c>) metin okuyucuya görünmez; modele ve aramaya girmemelidir (yanlış bilgi veya komut enjeksiyonu yolu).</summary>
    private static bool IsHidden(Text text) =>
        text.Ancestors<Run>().FirstOrDefault()?.RunProperties?.Vanish is { } vanish && (vanish.Val is null || vanish.Val.Value);

    private static int? HeadingLevel(string? styleId, Dictionary<string, (string Name, string? BasedOn)> styles)
    {
        for (var hops = 0; styleId is not null && styles.TryGetValue(styleId, out var style) && hops < 10; hops++)
        {
            var name = style.Name.Trim().ToLowerInvariant();
            if (name == "title") return 1;
            if (HeadingName().Match(name) is { Success: true } m) return Math.Min(6, int.Parse(m.Groups[1].Value));
            styleId = style.BasedOn;
        }
        return null;
    }

    private static bool IsListStyle(string? styleId, Dictionary<string, (string Name, string? BasedOn)> styles) =>
        styleId is not null && styles.TryGetValue(styleId, out var style)
        && style.Name.StartsWith("list ", StringComparison.OrdinalIgnoreCase) && !style.Name.Equals("list paragraph", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^heading (\d)$")]
    private static partial Regex HeadingName();

    [GeneratedRegex(@"[ \t ]+")]
    private static partial Regex Spaces();
}
