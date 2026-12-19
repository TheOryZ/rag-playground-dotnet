using System.Text;
using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;
using RagPlayground.Tests.Integration;
using Xunit.Abstractions;

namespace RagPlayground.Tests.Evaluation;

/// <summary>
/// OWASP LLM02/LLM09: OWASP, yetkilendirmenin arama sorgusunun İÇİNDE yapılmasını ister. Biz gizli parçaları arama sonrasında eliyoruz (ModelRouter.ForHosted):
/// model gizli parçayı görmez, ama gizli parçalar ilk TopK içinde yer tutarsa meşru parçaların yerini alır. Bu deney bunu ölçer: gizli olmayan sorularda
/// ilk 4 sonucun kaçı gizli, elendikten sonra beklenen belge hâlâ var mı? Çalıştırma: RAG_RUN_EVAL=1 dotnet test --filter OwaspCrowdingExperiment.
/// docs/experiments/owasp-confidential-crowding.md dosyasını yazar.
/// </summary>
[Collection("E2E")]
public sealed class OwaspCrowdingExperiment(RetrievalEndToEndFixture fixture, ITestOutputHelper output)
{
    private static readonly (string Question, string Expected)[] Extra =
    [
        ("How much is the home office allowance?", "hr/remote-work-policy.md"),
        ("Which expenses need director approval?", "hr/expense-reimbursement.md"),
        ("What happens if a driver breaks the driving time rules?", "hr/driver-working-hours.md"),
        ("What does onboarding for a new employee include?", "hr/onboarding-checklist.md"),
        ("How many days of annual leave does a new employee get?", "hr/annual-leave-policy.md"),
        ("What is the process after a vehicle accident with injuries?", "safety/vehicle-accident-procedure.md"),
        ("What are the rules for working from home?", "hr/remote-work-policy.md"),
        ("How are expenses reimbursed?", "hr/expense-reimbursement.md")
    ];

    private sealed record Row(string Question, string Expected, int Total, int Confidential, bool BeforeHasExpected, bool AfterHasExpected, int Kept);

    [EvaluationFact]
    public async Task Measure_ConfidentialCrowding()
    {
        var retriever = new Retriever(fixture.Store, fixture.Embedder);
        var router = new ModelRouter(new RoutingOptions([], []));

        var cases = GoldenQuestions.Answerable().Where(q => q.ExpectedSource is not null && !q.Id.StartsWith("sales") && !q.Id.StartsWith("mixed"))
            .Select(q => (q.En, q.ExpectedSource!)).Concat(Extra).ToList();

        var rows = new List<Row>();
        foreach (var (question, expected) in cases)
        {
            var found = await retriever.RetrieveAsync(question, default);
            var kept = router.ForHosted(found).Kept;
            rows.Add(new Row(question, expected, found.Count, found.Count(r => r.Chunk.Confidential),
                found.Any(r => r.Chunk.SourcePath == expected), kept.Any(r => r.Chunk.SourcePath == expected), kept.Count));
        }

        var path = Path.Combine(GoldenQuestions.RepoRoot(), "docs", "experiments", "owasp-confidential-crowding.md");
        await File.WriteAllTextAsync(path, Report(rows));
        output.WriteLine(Report(rows));
    }

    private static string Report(List<Row> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Experiment: do confidential chunks crowd out legitimate ones? (OWASP LLM02, LLM09)").AppendLine();
        sb.AppendLine($"Measured {DateTime.Now:yyyy-MM-dd} with `OwaspCrowdingExperiment`, real SQL Server + bge-m3, TopK 4, MinScore 0.45, the 26 synthetic documents (2 confidential: `hr/salary-bands.md`, `hr/disciplinary-case-log.md`). {rows.Count} questions that are **not** about confidential content (the English golden questions plus {rows.Count - GoldenQuestions.Answerable().Count(q => q.ExpectedSource is not null && !q.Id.StartsWith("sales") && !q.Id.StartsWith("mixed"))} extra HR and policy questions). The hosted path removes confidential chunks after the search (`ModelRouter.ForHosted`); OWASP recommends scoping inside the index query instead.").AppendLine();
        sb.AppendLine("| Question | Expected source | Retrieved | Confidential among them | Expected before | Expected after removal | Kept |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var r in rows)
            sb.AppendLine($"| {r.Question} | `{r.Expected}` | {r.Total} | {r.Confidential} | {(r.BeforeHasExpected ? "yes" : "NO")} | {(r.AfterHasExpected ? "yes" : "NO")} | {r.Kept} |");
        var withConfidential = rows.Count(r => r.Confidential > 0);
        var lost = rows.Count(r => r.BeforeHasExpected && !r.AfterHasExpected);
        sb.AppendLine().AppendLine($"**Summary:** {withConfidential} of {rows.Count} questions had at least one confidential chunk in the top 4 (removed before the hosted model); the expected document was lost because of the removal in {lost} of {rows.Count}. {rows.Count(r => !r.BeforeHasExpected)} questions did not have the expected document in the top 4 even before removal (plain retrieval misses, unrelated to confidentiality).");
        sb.AppendLine().AppendLine("Limits: one embedding model, one small corpus, TopK 4. With a larger corpus and more confidential documents the effect would grow; scoping the filter inside the index query (the SQL `WHERE`) would remove it and is not done here.");
        return sb.ToString();
    }
}
