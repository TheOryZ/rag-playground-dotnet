using RagPlayground.Core.Answering;

namespace RagPlayground.Tests.Answering;

public class LanguageDetectorTests
{
    [Theory]
    [InlineData("Yakıt ek ücreti yüzde kaç?")]
    [InlineData("Fransa'nın başkenti neresidir?")]
    [InlineData("Gümrük belgeleri tır sınıra ulaşmadan en az ne kadar önce teslim edilmelidir?")]
    [InlineData("TMS için kurtarma süresi hedefi (RTO) nedir?")]
    [InlineData("Depo içinde forklift hız sınırı nedir?")]
    [InlineData("Yakit ek ucreti yuzde kac?")]               // typed without Turkish letters
    [InlineData("Izin gunu nasil hesaplanir")]               // no diacritics, keyword "nasil"
    public void Turkish_IsDetected(string text) =>
        Assert.Equal("tr", LanguageDetector.Detect(text));

    [Theory]
    [InlineData("What is the fuel surcharge?")]
    [InlineData("How many annual leave days after 5 years?")]
    [InlineData("What is the maximum parcel weight?")]
    [InlineData("Zürich office opening hours?")]             // ü alone is not Turkish
    [InlineData("Send the report to Müller")]
    [InlineData("TMS RTO")]
    [InlineData("")]
    [InlineData("   ")]
    public void EnglishAndOthers_FallBackToEnglish(string text) =>
        Assert.Equal("en", LanguageDetector.Detect(text));
}
