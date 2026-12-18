using Microsoft.Extensions.AI;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Infrastructure.Ai;
using RagPlayground.Tests.Fakes;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Integration;

/// <summary>
/// Gerçek arama (bge-m3 + SQL Server) ve gerçek veri seti (gizli belgeler front matter ile işaretli), ama sohbet modelleri SAHTE:
/// yönlendirmenin gizli içeriği buluta sızdırmadığını modelin ne dediğinden bağımsız olarak denetler. Yapılandırma listeleri boştur;
/// gizlilik yalnızca belgelerin kendi işaretinden gelir.
/// </summary>
[Trait("Category", "Integration")]
[Collection("E2E")]
public sealed class ConfidentialityEndToEndTests(RetrievalEndToEndFixture fixture, ITestOutputHelper output)
{
    internal static readonly string[] ConfidentialSources = ["hr/disciplinary-case-log.md", "hr/salary-bands.md"];   // ordinal order

    private (RagAnswerer Answerer, FakeChatClient Local, FakeChatClient Hosted) Setup()
    {
        var local = new FakeChatClient("local answer");
        var hosted = new FakeChatClient("hosted answer");
        var router = new ModelRouter(new RoutingOptions([], []));
        var chat = new ModelRoutingChatClient(local, hosted, router);
        return (new RagAnswerer(new Retriever(fixture.Store, fixture.Embedder), chat), local, hosted);
    }

    [Fact]
    public void TheDataset_MarksExactlyTheTwoConfidentialDocuments()
    {
        var root = GoldenQuestions.RepoRoot();
        var marked = RagPlayground.Core.Ingestion.DocumentLoader.LoadDirectory(Path.Combine(root, "data", "kestrel-haul"),
                [new RagPlayground.Infrastructure.Documents.DocxExtractor(), new RagPlayground.Infrastructure.Documents.PdfExtractor()])
            .Where(d => d.Confidential).Select(d => d.RelativePath).Order().ToArray();

        Assert.Equal(ConfidentialSources, marked);
    }

    [Theory]
    [InlineData("What is the salary band for a depot manager?")]
    [InlineData("Depo müdürünün maaş bandı nedir?")]
    [InlineData("How much bonus can a team lead earn?")]
    [InlineData("Which disciplinary cases are open?")]
    [InlineData("Disiplin vakalarında yazılı uyarı kaç ay sonra dosyadan çıkar?")]
    public async Task QuestionAboutConfidentialDocuments_StaysLocal_InEnglishAndTurkish(string question)
    {
        var (answerer, local, hosted) = Setup();

        var answer = await answerer.AskAsync(question, default);

        output.WriteLine($"{question} -> {answer.Route?.ReasonCode} sources=[{string.Join(", ", answer.Sources)}]");
        Assert.Equal("SENSITIVE_LOCAL", answer.Route?.ReasonCode);
        Assert.Equal(0, hosted.Calls);
        Assert.Equal(1, local.Calls);
    }

    [Theory]
    [MemberData(nameof(GoldenQuestions.AnswerableIdAndLanguage), MemberType = typeof(GoldenQuestions))]
    public async Task ForEveryGoldenQuestion_ConfidentialTextNeverReachesTheHostedModel(string id, string language)
    {
        var q = GoldenQuestions.Answerable().Single(x => x.Id == id);
        var question = GoldenQuestions.Text(q, language);
        var (answerer, local, hosted) = Setup();
        var retrieved = await new Retriever(fixture.Store, fixture.Embedder).RetrieveAsync(question, default);
        var confidential = retrieved.Where(r => r.Chunk.Confidential).Select(r => r.Chunk).ToList();

        var answer = await answerer.AskAsync(question, default);

        output.WriteLine($"{id} [{language}] -> {answer.Route?.Target} {answer.Route?.ReasonCode}; confidential chunks retrieved: {confidential.Count}");
        var sentToHosted = string.Join("\n", hosted.LastMessages.Select(m => m.Text));
        foreach (var c in confidential)
        {
            Assert.DoesNotContain(c.Content, sentToHosted);
            Assert.DoesNotContain(c.SourcePath, sentToHosted);
        }
        Assert.DoesNotContain(answer.Sources, s => ConfidentialSources.Contains(s) && answer.Route?.Target == ModelTarget.Hosted);
    }
}
