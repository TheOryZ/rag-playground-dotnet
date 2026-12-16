using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;
using RagPlayground.Core.Retrieval;

namespace RagPlayground.Tests.Answering;

public class GroundingCheckTests
{
    private static RetrievedChunk Chunk(string content, string heading = "H") =>
        new(new Chunk("a.md", "x", heading, 0, content, "h"), 0.9);

    private static GroundingResult Verify(string answer, string question = "How much?", params string[] chunkTexts) =>
        GroundingCheck.Verify(answer, question, chunkTexts.Select(t => Chunk(t)).ToList());

    [Fact]
    public void AValue_InTheChunks_IsSupported() =>
        Assert.True(Verify("The surcharge is 7.5%.", chunkTexts: "Fuel surcharge: 7.5% of freight.").Supported);

    [Fact]
    public void AnInventedValue_IsNotSupported_AndIsNamed()
    {
        var result = Verify("You get 28 days.", chunkTexts: "Annual leave is 25 days.");

        Assert.False(result.Supported);
        Assert.Equal(["28"], result.UnsupportedValues);
    }

    [Theory]
    [InlineData("%7,5", "7.5% of freight")]
    [InlineData("7.5%", "yüzde 7,5")]
    [InlineData("31,5 kg", "maximum 31.5 kg")]
    [InlineData("31.50 kg", "31.5 kg")]
    [InlineData("100,000 rows", "limited to 100.000 rows")]
    [InlineData("100.000 satır", "limited to 100,000 rows")]
    [InlineData("1,000,000", "1.000.000 total")]
    [InlineData("1.234,5", "1,234.5")]
    [InlineData("08:00", "opens 8:00")]
    [InlineData("22:00", "window 22:00 to 23:00")]
    public void TheSameValue_WrittenInAnotherFormat_IsSupported(string answer, string chunk) =>
        Assert.True(Verify(answer, chunkTexts: chunk).Supported);

    [Fact]
    public void ADifferentValue_WithTheSameDigits_IsNotSupported() =>
        Assert.False(Verify("7.55%", chunkTexts: "7.5%").Supported);

    [Fact]
    public void AValue_OnlyInTheQuestion_IsSupported() =>
        Assert.True(Verify("After 5 years it is higher.", "How much leave after 5 years of service?", "Longer service earns more leave.").Supported);

    [Fact]
    public void AValue_InAChunkHeading_IsSupported() =>
        Assert.True(GroundingCheck.Verify("Within 24 hours.", "When?", [Chunk("Documents must arrive.", heading: "Customs > Deadline 24 hours")]).Supported);

    [Fact]
    public void AnAnswerWithoutValues_IsSupported() =>
        Assert.True(Verify("Use the self-service reset on the login page.", chunkTexts: "Anything else.").Supported);

    [Fact]
    public void NumberWords_AreIgnored() =>
        Assert.True(Verify("It takes four hours.", chunkTexts: "RTO is 4 hours.").Supported);

    [Fact]
    public void ListNumbering_IsNotTreatedAsAValue() =>
        Assert.True(Verify("1. Call dispatch.\n2) Note the tracking number.\n3. Wait.", chunkTexts: "Call dispatch and note the tracking number.").Supported);

    [Fact]
    public void AValue_InTheMiddleOfALine_AfterANumberedItem_IsStillChecked() =>
        Assert.False(Verify("1. Pay 99 EUR.", chunkTexts: "Pay 12 EUR.").Supported);

    [Fact]
    public void EveryValue_MustBeSupported_AndAllMissingOnesAreNamed()
    {
        var result = Verify("12 EUR and 40 EUR and 99 EUR", chunkTexts: "The fee is 12 EUR.");

        Assert.False(result.Supported);
        Assert.Equal(["40", "99"], result.UnsupportedValues);
    }

    [Fact]
    public void NoChunks_AnyValueIsUnsupported() =>
        Assert.False(GroundingCheck.Verify("It is 5.", "q", []).Supported);

    [Fact]
    public void TurkishSuffixes_AfterANumber_DoNotChangeTheValue() =>
        Assert.True(Verify("Süre 24'ü geçmemeli, 7,5'i değil.", chunkTexts: "24 saat ve 7,5 oran").Supported);

    [Theory]
    [InlineData("TMS için RTO 4 saattir.", "The recovery time objective is four hours.")]
    [InlineData("It is 4 hours.", "RTO: dört saat içinde geri getirilmelidir.")]
    [InlineData("Within 24 hours.", "Documents are due twenty-four hours before.")]
    [InlineData("Up to 3 times.", "The rest can be reduced at most three times.")]
    [InlineData("10 gün içinde.", "Ödeme On gün içinde yapılır, ücret iade edilir.")]
    public void ANumberWritten_AsAWordInTheDocuments_SupportsTheDigits(string answer, string chunk) =>
        Assert.True(Verify(answer, chunkTexts: chunk).Supported);

    [Fact]
    public void TheEnglishWordOn_IsNotTheNumberTen() =>
        Assert.False(Verify("It takes 10 minutes.", chunkTexts: "Work on the dock and report on arrival.").Supported);

    [Fact]
    public void AWordNumberInTheDocuments_DoesNotSupportADifferentValue() =>
        Assert.False(Verify("It is 5 hours.", chunkTexts: "The recovery time objective is four hours.").Supported);
}
