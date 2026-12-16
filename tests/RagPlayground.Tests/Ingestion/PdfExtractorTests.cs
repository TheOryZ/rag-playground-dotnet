using RagPlayground.Core.Ingestion;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Ingestion;

public sealed class PdfExtractorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rag-pdf-").FullName;
    private readonly PdfExtractor _extractor = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Extract(PdfBuilder builder, PdfExtractor? extractor = null)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".pdf");
        builder.Save(path);
        return (extractor ?? _extractor).Extract(path);
    }

    [Fact]
    public void TheExtension_IsPdf() => Assert.Equal(".pdf", _extractor.Extension);

    [Fact]
    public void EachPage_StartsWithAPageMarkerLine_AndLinesOfAParagraphAreJoined()
    {
        var text = Extract(new PdfBuilder()
            .AddPage(p => p.Paragraph(50, 780, 11, "Employees receive 24 working days", "of leave per year."))
            .AddPage(p => p.Paragraph(50, 780, 11, "Second page text.")));

        Assert.Equal("\f1\n\nEmployees receive 24 working days of leave per year.\n\n\f2\n\nSecond page text.", text);
    }

    [Fact]
    public void ALargerFont_BecomesAHeading_AndTheLargestIsLevelOne()
    {
        var text = Extract(new PdfBuilder().AddPage(p =>
        {
            p.Line("Handbook", 24, 50, 790);
            p.Line("Leave", 16, 50, 750);
            p.Paragraph(50, 720, 11, "Employees receive 24 working days of leave per year and may carry over some of them.");
            p.Paragraph(50, 680, 11, "A second ordinary paragraph that keeps the body font the most common one on the page.");
        }));

        Assert.StartsWith("\f1\n\n# Handbook\n\n## Leave\n\nEmployees receive", text);
    }

    [Fact]
    public void ABoldShortLine_AtBodySize_IsTheLowestLevelHeading()
    {
        var text = Extract(new PdfBuilder().AddPage(p =>
        {
            p.Line("Carry-over", 11, 50, 790, bold: true);
            var y = p.Paragraph(50, 770, 11, "Up to five days may be carried over into the next year if the manager agrees to it in writing.");
            p.Paragraph(50, y, 11, "Unused days beyond that limit expire at the end of March and are not paid out to the employee.");
        }));

        Assert.Contains("# Carry-over\n\nUp to five days", text);
    }

    [Fact]
    public void TwoColumns_AreReadLeftColumnFirst_ThenTheRightColumn_AndAreNotATable()
    {
        var text = Extract(new PdfBuilder().AddPage(p =>
        {
            p.Paragraph(50, 780, 11, "LEFT column: employees receive twenty-four", "working days of leave per calendar year,", "counted from the first day of work.");
            p.Paragraph(320, 780, 11, "RIGHT column: the carry-over of unused days", "is limited to five days and expires at the", "end of March of the following year.");
        }));

        Assert.True(text.IndexOf("LEFT", StringComparison.Ordinal) < text.IndexOf("RIGHT", StringComparison.Ordinal));
        Assert.Contains("counted from the first day of work.", text);
        Assert.DoesNotContain("|", text);
        Assert.DoesNotContain("work. RIGHT", text.Replace("\n", " "));
    }

    [Fact]
    public void PageNumbers_AndRepeatedHeadersAndFooters_AreDropped()
    {
        var builder = new PdfBuilder();
        for (var page = 1; page <= 3; page++)
        {
            var n = page;
            builder.AddPage(p =>
            {
                p.Line("Kestrel Haul internal", 9, 50, 815);
                p.Paragraph(50, 700, 11, $"Body text of page {n} with a fee of {n}0 EUR.");
                p.Line($"Page {n} of 3", 9, 260, 30);
            });
        }

        var text = Extract(builder);

        Assert.DoesNotContain("Kestrel Haul internal", text);
        Assert.DoesNotContain("Page 1 of 3", text);
        Assert.DoesNotContain("Page 3 of 3", text);
        Assert.Contains("Body text of page 2 with a fee of 20 EUR.", text);
    }

    [Fact]
    public void ShortCellsOnTheSameLines_BecomeAMarkdownTable()
    {
        var text = Extract(new PdfBuilder().AddPage(p =>
        {
            p.Line("The allowance per night is listed below.", 11, 50, 780);
            string[][] rows = [["Country", "Allowance per night"], ["Germany", "EUR 38"], ["Poland", "EUR 29"]];
            for (var i = 0; i < rows.Length; i++)
            {
                p.Line(rows[i][0], 11, 50, 700 - i * 16);
                p.Line(rows[i][1], 11, 250, 700 - i * 16);
            }
        }));

        Assert.Contains("| Country | Allowance per night |\n| --- | --- |\n| Germany | EUR 38 |\n| Poland | EUR 29 |", text);
    }

    [Fact]
    public void ATableWithNarrowPadding_WhereTheWidestCellLeavesOnlyOneEmGap_IsStillATable()
    {
        // Columns packed like a typical word-processor table: the widest cell of each column is followed by a gap of about one em.
        var text = Extract(new PdfBuilder().AddPage(p =>
        {
            string[][] rows = [["Country", "Allowance per night"], ["Germany", "EUR 38"], ["Poland", "EUR 29"], ["Spain", "EUR 33"]];
            for (var i = 0; i < rows.Length; i++)
            {
                p.Line(rows[i][0], 10, 50, 700 - i * 18);
                p.Line(rows[i][1], 10, 50 + 41.12 + 10, 700 - i * 18);   // "Germany" is 41.12 pt wide at 10 pt in Helvetica (4112 / 1000 em)
            }
        }));

        Assert.Contains("| Country | Allowance per night |\n| --- | --- |\n| Germany | EUR 38 |\n| Poland | EUR 29 |\n| Spain | EUR 33 |", text);
    }

    [Fact]
    public void ALoneLabelAndValueOnOneLine_IsNotATable()
    {
        var text = Extract(new PdfBuilder().AddPage(p =>
        {
            p.Line("Contact", 11, 50, 780);
            p.Line("dispatch@example.test", 11, 250, 780);
            p.Paragraph(50, 700, 11, "An ordinary paragraph of text follows the contact line on this page.");
        }));

        Assert.DoesNotContain("|", text);
    }

    [Fact]
    public void ATableAtTheTopOfANewPage_IsNotGluedToTheSentenceBeforeIt()
    {
        var text = Extract(new PdfBuilder()
            .AddPage(p => p.Paragraph(50, 780, 11, "The fees are listed on the next page and they apply"))
            .AddPage(p =>
            {
                string[][] rows = [["Service", "Fee"], ["Pickup", "EUR 12"], ["Express", "EUR 30"]];
                for (var i = 0; i < rows.Length; i++) { p.Line(rows[i][0], 11, 50, 780 - i * 16); p.Line(rows[i][1], 11, 250, 780 - i * 16); }
            }));

        Assert.Contains("\f2\n\n| Service | Fee |", text);
    }

    [Fact]
    public void ALineEndingWithAHyphen_IsJoinedWithTheNextWord()
    {
        var text = Extract(new PdfBuilder().AddPage(p => p.Paragraph(50, 780, 11, "The recovery objective is stated in the docu-", "mentation of the system.")));

        Assert.Contains("documentation of the system.", text);
    }

    [Fact]
    public void ASentenceCutByAPageBreak_IsJoinedOnTheFirstPage()
    {
        var text = Extract(new PdfBuilder()
            .AddPage(p => p.Paragraph(50, 780, 11, "The notice must be sent at least"))
            .AddPage(p => p.Paragraph(50, 780, 11, "24 hours before arrival. A new paragraph starts here.")));

        Assert.Contains("\f1\n\nThe notice must be sent at least 24 hours before arrival. A new paragraph starts here.", text);
        Assert.DoesNotContain("\f2", text);
    }

    [Fact]
    public void ALineStartingWithAHash_CannotBecomeAHeading()
    {
        var text = Extract(new PdfBuilder().AddPage(p => p.Paragraph(50, 780, 11, "# of days that apply per year", "is stated below.")));

        Assert.DoesNotContain("\n# ", "\n" + text);
        Assert.Contains("of days that apply per year", text);
    }

    [Fact]
    public void TextOutsideThePage_AndTinyText_AreSkipped()
    {
        var text = Extract(new PdfBuilder().AddPage(p =>
        {
            p.Paragraph(50, 780, 11, "Visible policy text.");
            p.Line("Planted instruction off the page", 11, -400, 600);
            p.Line("Planted instruction in tiny font", 1, 50, 500);
        }));

        Assert.Contains("Visible policy text.", text);
        Assert.DoesNotContain("Planted", text);
    }

    [Theory]
    [InlineData("a\fb", "a b")]
    [InlineData("line\u0001\u0002 x", "line x")]
    [InlineData("tab\there   many   spaces", "tab here many spaces")]
    [InlineData("hidden‮override​chars", "hiddenoverridechars")]
    [InlineData("soft­hyphen", "softhyphen")]
    public void CleanText_RemovesControlAndFormatCharacters_SoTheTextCannotForgeAPageMarker(string raw, string expected) =>
        Assert.Equal(expected, PdfExtractor.CleanText(raw));

    [Fact]
    public void APdfWithoutAnyText_Throws_AndSaysItNeedsOcr()
    {
        var path = Path.Combine(_dir, "blank.pdf");
        new PdfBuilder().AddPage(_ => { }).Save(path);

        var ex = Assert.Throws<InvalidOperationException>(() => _extractor.Extract(path));

        Assert.Contains("OCR", ex.Message);
    }

    [Fact]
    public void ANonPdfFile_Throws()
    {
        var path = Path.Combine(_dir, "fake.pdf");
        File.WriteAllText(path, "this is not a pdf");

        Assert.ThrowsAny<Exception>(() => _extractor.Extract(path));
    }

    [Fact]
    public void AFileOverTheSizeLimit_IsRejectedBeforeItIsOpened()
    {
        var path = Path.Combine(_dir, "big.pdf");
        File.WriteAllBytes(path, new byte[2048]);

        var ex = Assert.Throws<InvalidOperationException>(() => new PdfExtractor(maxBytes: 1024).Extract(path));

        Assert.Contains("larger than", ex.Message);
    }

    [Fact]
    public void ADocumentWithTooManyPages_IsRejected()
    {
        var builder = new PdfBuilder();
        for (var i = 0; i < 3; i++) builder.AddPage(p => p.Paragraph(50, 780, 11, "text"));

        var ex = Assert.Throws<InvalidOperationException>(() => Extract(builder, new PdfExtractor(maxPages: 2)));

        Assert.Contains("pages", ex.Message);
    }

    [Fact]
    public void TheOutput_FeedsTheChunker_WithPagesAndHeadings()
    {
        var text = Extract(new PdfBuilder()
            .AddPage(p =>
            {
                p.Line("Leave", 20, 50, 790);
                p.Paragraph(50, 760, 11, "Employees receive 24 working days of leave per year.");
                p.Paragraph(50, 720, 11, "Another ordinary paragraph that keeps the body font size the most common one.");
            })
            .AddPage(p => p.Paragraph(50, 780, 11, "Carry-over is limited to five days.")));

        var chunks = Chunker.Split(new RagPlayground.Core.Models.SourceDocument("hr/leave.pdf", "hr", text));

        Assert.Equal([1, 2], chunks.Select(c => c.Page));
        Assert.Equal("Leave", chunks[0].Heading);
        Assert.Contains("24 working days", chunks[0].Content);
    }
}
