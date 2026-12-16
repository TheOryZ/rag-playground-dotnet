using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace RagPlayground.Tests.Fakes;

/// <summary>Testler için küçük, gerçek bir PDF üreticisi (PdfPig'in yazıcısı): metin satırları, boyutlar, sütunlar, üst/alt bilgi.</summary>
public sealed class PdfBuilder
{
    private readonly PdfDocumentBuilder _builder = new();
    private readonly PdfDocumentBuilder.AddedFont _regular;
    private readonly PdfDocumentBuilder.AddedFont _bold;

    public PdfBuilder()
    {
        _regular = _builder.AddStandard14Font(Standard14Font.Helvetica);
        _bold = _builder.AddStandard14Font(Standard14Font.HelveticaBold);
    }

    public sealed class Page
    {
        private readonly PdfPageBuilder _page;
        private readonly PdfBuilder _owner;
        internal Page(PdfPageBuilder page, PdfBuilder owner) { _page = page; _owner = owner; }

        /// <summary>Tek satır, verilen noktada. y yukarı doğru artar (A4 yüksekliği 842).</summary>
        public Page Line(string text, double size, double x, double y, bool bold = false)
        {
            _page.AddText(text, size, new PdfPoint(x, y), bold ? _owner._bold : _owner._regular);
            return this;
        }

        /// <summary>Satır aralığı 1,3 x boyut olan bir paragraf; sonraki paragrafın y'sini döndürür.</summary>
        public double Paragraph(double x, double yTop, double size, params string[] lines)
        {
            var y = yTop;
            foreach (var line in lines) { Line(line, size, x, y); y -= size * 1.3; }
            return y - size * 1.3;   // one blank line between paragraphs
        }
    }

    public PdfBuilder AddPage(Action<Page> draw)
    {
        draw(new Page(_builder.AddPage(PageSize.A4), this));
        return this;
    }

    public PdfBuilder Save(string path)
    {
        File.WriteAllBytes(path, _builder.Build());
        return this;
    }
}
