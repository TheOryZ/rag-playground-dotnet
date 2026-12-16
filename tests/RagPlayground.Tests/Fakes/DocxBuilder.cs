using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace RagPlayground.Tests.Fakes;

/// <summary>Testler için küçük, gerçek bir .docx üreticisi (başlık/liste stilleri, tablo, silinmiş metin).</summary>
public sealed class DocxBuilder
{
    private readonly List<OpenXmlElement> _body = [];
    private readonly Dictionary<string, (string Name, string? BasedOn)> _styles = new()
    {
        ["Title"] = ("title", null),
        ["Heading1"] = ("heading 1", null), ["Heading2"] = ("heading 2", null), ["Heading3"] = ("heading 3", null),
        ["ListBullet"] = ("List Bullet", null),
    };

    /// <summary>Stil kimliği ile adı ayrı olabilir: yerelleştirilmiş Word "Başlık 1" için kimlik "Balk1", dosyadaki ad yine "heading 1" olur.</summary>
    public DocxBuilder Style(string id, string name, string? basedOn = null)
    {
        _styles[id] = (name, basedOn);
        return this;
    }

    public DocxBuilder Paragraph(string text, string? style = null) => Add(Make(style, null, new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve })));

    public DocxBuilder ListItem(string text, int level = 0) => Add(Make(null, level, new Run(new Text(text))));

    public DocxBuilder Raw(Paragraph paragraph) => Add(paragraph);

    public DocxBuilder Table(params string[][] rows) =>
        Add(new Table(rows.Select(row => new TableRow(row.Select(cell => new TableCell(new Paragraph(new Run(new Text(cell)))))))));

    public DocxBuilder Save(string path)
    {
        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();
        main.Document = new Document(new Body(_body.Select(e => e.CloneNode(true))));
        var stylesPart = main.AddNewPart<StyleDefinitionsPart>();
        stylesPart.Styles = new Styles(_styles.Select(kv =>
        {
            var style = new Style(new StyleName { Val = kv.Value.Name }) { Type = StyleValues.Paragraph, StyleId = kv.Key };
            if (kv.Value.BasedOn is not null) style.Append(new BasedOn { Val = kv.Value.BasedOn });
            return style;
        }));
        return this;
    }

    private DocxBuilder Add(OpenXmlElement element)
    {
        _body.Add(element);
        return this;
    }

    private static Paragraph Make(string? style, int? listLevel, params OpenXmlElement[] runs)
    {
        var paragraph = new Paragraph();
        if (style is not null || listLevel is not null)
        {
            var props = new ParagraphProperties();
            if (style is not null) props.Append(new ParagraphStyleId { Val = style });
            if (listLevel is not null) props.Append(new NumberingProperties(new NumberingLevelReference { Val = listLevel }, new NumberingId { Val = 1 }));
            paragraph.Append(props);
        }
        paragraph.Append(runs);
        return paragraph;
    }
}
