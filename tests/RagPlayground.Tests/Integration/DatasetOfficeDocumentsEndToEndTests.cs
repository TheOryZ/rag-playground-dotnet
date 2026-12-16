using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Infrastructure.Documents;
using RagPlayground.Tests.Fakes;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Veri setindeki gerçek Word ve PDF dosyaları (tools/generate-sample-documents.py ile üretildi): gerçek bge-m3 + SQL Server ile geri getirme,
/// başlık yolu, tablo satırları, sayfa numarası ve kaynak gösterimi. Üst/alt bilgi metninin hiçbir parçaya girmediği de doğrulanır.
/// </summary>
[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class DatasetOfficeDocumentsEndToEndTests(RetrievalEndToEndFixture fixture)
{
    private const string Word = "operations/depot-facilities-guide.docx";
    private const string Pdf = "customer/parcel-locker-guide.pdf";

    private Retriever Retriever => new(fixture.Store, fixture.Embedder);

    private static string DatasetFile(string relative) =>
        Path.Combine(GoldenQuestions.RepoRoot(), "data", "kestrel-haul", relative.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public async Task AWordQuestion_FindsTheWordDocument_WithItsHeading()
    {
        var top = (await Retriever.RetrieveAsync("When does the depot cafeteria open?", default)).First();

        Assert.Equal(Word, top.Chunk.SourcePath);
        Assert.Equal("Cafeteria", top.Chunk.Heading);
        Assert.Contains("07:45", top.Chunk.Content);
        Assert.Null(top.Chunk.Page);   // Word has no page numbers
    }

    [Fact]
    public async Task ATableRowInTheWordDocument_IsFound()
    {
        var results = await Retriever.RetrieveAsync("How many hours may a visitor stay in parking zone B?", default);

        Assert.Contains(results, r => r.Chunk.SourcePath == Word && r.Chunk.Content.Contains("| B | 4 hours |"));
    }

    [Theory]
    [InlineData("What is the maximum weight for a large parcel locker?", "| Large | 20 kg | 60 x 40 x 40 cm |", 1)]
    [InlineData("How long is the locker collection code valid?", "valid for 48 hours", 2)]
    public async Task APdfQuestion_FindsThePdf_OnTheRightPage(string question, string expectedText, int expectedPage)
    {
        var results = await Retriever.RetrieveAsync(question, default);

        var hit = results.First(r => r.Chunk.SourcePath == Pdf && r.Chunk.Content.Contains(expectedText));
        Assert.Equal(expectedPage, hit.Chunk.Page);
    }

    [Theory]
    [InlineData("What is the maximum weight for a large parcel locker?", "20 kg", $"{Pdf} (p. 1)")]
    [InlineData("How long is the locker collection code valid?", "48 hours", $"{Pdf} (p. 2)")]
    public async Task TheAnswer_CitesThePdfWithItsPage(string question, string reply, string expectedSource)
    {
        var answer = await new RagAnswerer(Retriever, new FakeChatClient(reply)).AskAsync(question, default);

        Assert.Contains(expectedSource, answer.Sources);
    }

    [Fact]
    public void HeadersFootersAndPageNumbers_NeverEnterTheExtractedText()
    {
        var word = new DocxExtractor().Extract(DatasetFile(Word));
        var pdf = new PdfExtractor().Extract(DatasetFile(Pdf));

        Assert.DoesNotContain("internal use", word);
        Assert.DoesNotContain("maintained by Facilities Management", word);
        Assert.DoesNotContain("customer information", pdf);
        Assert.DoesNotContain("Page 1", pdf);
        Assert.DoesNotContain("Page 2", pdf);
    }
}
