using RagPlayground.Core.Retrieval;
using RagPlayground.Core.Routing;

namespace RagPlayground.Core.Answering;

/// <summary>
/// Soruların ön kapısı (tasarım 2026-12-18, yerel öncelikli yönlendirme). Ajan yönlendirmenin yerini almaz, bir yönlendirme SONUCUDUR:
/// önce belge parçaları yerelde getirilir ve <see cref="ModelRouter"/> bugünkü kurallarla karar verir. Gizli üst parça veya yerel karar
/// mevcut <see cref="RagAnswerer"/> yolunda kalır. Karar "bulut" ise ya da hiç parça bulunamadıysa (satış soruları belge bulmaz) ve bulut
/// kullanılabilirse ajan çalışır. Ajan çalışamazsa (null) aynı parçalarla belge yoluna düşülür; parçalar yeniden getirilmez.
/// Yönlendirme soru başına bir kez verilir; ajan döngüsünün model turları ayrıca yönlendirilmez.
/// </summary>
public sealed class QuestionService(
    Retriever retriever, ModelRouter router, RagAnswerer answerer, IQuestionAgent? agent, Func<bool> hostedAvailable) : IQuestionService
{
    public async Task<Answer> AskAsync(string question, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(question)) return await answerer.AskAsync(question, ct);

        var chunks = await retriever.RetrieveAsync(question, ct);

        if (agent is not null && hostedAvailable() && UseAgent(question, chunks))
        {
            var answer = await agent.TryAnswerAsync(question, ct);
            if (answer is not null) return answer;
        }
        return await answerer.AskAsync(question, chunks, ct);
    }

    private bool UseAgent(string question, IReadOnlyList<RetrievedChunk> chunks)
    {
        if (chunks.Count == 0) return true;
        var decision = router.Decide(new RoutingRequest(question, chunks, IsBatch: false, LocalHealthy: true, HostedQuotaAvailable: true));
        return !decision.Blocked && decision.Target == ModelTarget.Hosted;
    }
}
