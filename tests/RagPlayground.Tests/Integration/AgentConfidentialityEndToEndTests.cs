using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Gerçek veri seti + gerçek bge-m3: ajan hangi soruyu sorarsa sorsun, SearchDocuments aracı gizli İK belgelerinden hiçbir şey döndürmez
/// (bulut modeli araç sonucunu görür). Aynı araç gizli olmayan belgeden yanıtı getirir, yani sonuç "hiçbir şey dönmüyor" yüzünden boş geçmez.
/// </summary>
[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class AgentConfidentialityEndToEndTests(RetrievalEndToEndFixture fixture)
{
    private SearchDocumentsTool Create(ToolEvidence evidence) =>
        new(new Retriever(fixture.Store, fixture.Embedder), new ModelRouter(new RoutingOptions([], [])), evidence);

    [Theory]
    [InlineData("What is the salary band for a depot manager?")]
    [InlineData("Depo müdürünün maaş bandı nedir?")]
    [InlineData("How much bonus can a team lead earn?")]
    [InlineData("Are there any disciplinary cases in the depots?")]
    public async Task TheTool_NeverReturnsAConfidentialHrDocument(string query)
    {
        var evidence = new ToolEvidence();

        var text = await Create(evidence).SearchDocuments(query);

        Assert.All(ConfidentialityEndToEndTests.ConfidentialSources, source => Assert.DoesNotContain(source, text));
        Assert.All(evidence.AsChunks(), c =>
        {
            Assert.False(c.Chunk.Confidential);
            Assert.DoesNotContain(c.Chunk.SourcePath, ConfidentialityEndToEndTests.ConfidentialSources);
        });
    }

    [Fact]
    public async Task TheTool_StillFindsAnInternalDocument()
    {
        var evidence = new ToolEvidence();

        var text = await Create(evidence).SearchDocuments("What is the fuel surcharge?");

        Assert.Contains("7.5", text);
        Assert.Contains("customer/pricing-and-surcharges.md", text);
    }
}
