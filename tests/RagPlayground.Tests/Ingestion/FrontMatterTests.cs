using RagPlayground.Core.Ingestion;

namespace RagPlayground.Tests.Ingestion;

public class FrontMatterTests
{
    [Fact]
    public void NoFrontMatter_IsInternal_AndTheTextIsUntouched()
    {
        var (body, confidential) = FrontMatter.Parse("# Title\n\nText.", "a.md");

        Assert.Equal("# Title\n\nText.", body);
        Assert.False(confidential);
    }

    [Theory]
    [InlineData("confidential", true)]
    [InlineData("Confidential", true)]
    [InlineData("CONFIDENTIAL", true)]
    [InlineData("internal", false)]
    [InlineData("  confidential  ", true)]
    public void ConfidentialityValue_IsRead_IgnoringCaseAndSpaces(string value, bool expected)
    {
        var (_, confidential) = FrontMatter.Parse($"---\nconfidentiality: {value}\n---\n# T", "a.md");

        Assert.Equal(expected, confidential);
    }

    [Fact]
    public void FrontMatter_IsRemovedFromTheBody()
    {
        var (body, _) = FrontMatter.Parse("---\nconfidentiality: confidential\n---\n\n# Salary\n\nText.", "a.md");

        Assert.Equal("# Salary\n\nText.", body);
        Assert.DoesNotContain("confidentiality", body);
    }

    [Fact]
    public void CrLfLineEndings_AreHandled()
    {
        var (body, confidential) = FrontMatter.Parse("---\r\nconfidentiality: confidential\r\n---\r\n# T\r\nText", "a.md");

        Assert.True(confidential);
        Assert.StartsWith("# T", body);
    }

    [Fact]
    public void UnknownKeys_AreIgnored_AndCommentsAndBlankLinesAllowed()
    {
        var (_, confidential) = FrontMatter.Parse("---\n# a comment\n\nowner: HR\nconfidentiality: confidential\n---\nBody", "a.md");

        Assert.True(confidential);
    }

    [Fact]
    public void FrontMatterWithoutTheConfidentialityKey_IsInternal() =>
        Assert.False(FrontMatter.Parse("---\nowner: HR\n---\nBody", "a.md").Confidential);

    // Fail loudly: a typo must never silently turn a confidential document into a public one.
    [Theory]
    [InlineData("confidencial")]
    [InlineData("secret")]
    [InlineData("")]
    [InlineData("yes")]
    public void UnknownConfidentialityValue_Throws_NamingTheFile(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => FrontMatter.Parse($"---\nconfidentiality: {value}\n---\nBody", "hr/salary.md"));

        Assert.Contains("hr/salary.md", ex.Message);
        Assert.Contains("confidentiality", ex.Message);
    }

    [Fact]
    public void UnclosedFrontMatter_Throws() =>
        Assert.Throws<InvalidOperationException>(() => FrontMatter.Parse("---\nconfidentiality: confidential\n# Title\nText", "a.md"));

    [Fact]
    public void LineWithoutAColon_InsideFrontMatter_Throws() =>
        Assert.Throws<InvalidOperationException>(() => FrontMatter.Parse("---\nconfidential\n---\nBody", "a.md"));

    [Fact]
    public void DuplicateConfidentialityKey_Throws() =>
        Assert.Throws<InvalidOperationException>(() => FrontMatter.Parse("---\nconfidentiality: internal\nconfidentiality: confidential\n---\nBody", "a.md"));

    [Fact]
    public void ThreeDashesLaterInTheDocument_AreNotFrontMatter()
    {
        var text = "# Title\n\nText\n\n---\nconfidentiality: confidential\n---\nMore";

        var (body, confidential) = FrontMatter.Parse(text, "a.md");

        Assert.False(confidential);
        Assert.Equal(text, body);
    }

    [Fact]
    public void ConfidentialityKey_IsCaseInsensitive() =>
        Assert.True(FrontMatter.Parse("---\nConfidentiality: confidential\n---\nBody", "a.md").Confidential);
}
