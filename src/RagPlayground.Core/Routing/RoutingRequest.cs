using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Routing;

/// <summary>
/// Yönlendirme kararı için gereken her şey. <paramref name="IsBatch"/>: yanıtı bekleyen bir kullanıcı yok.
/// <paramref name="PreviousAnswerUnsupported"/>: ilk cevap kanıt kontrolünden geçmedi, bu çağrı kural 7'nin tek bulut tekrarı (ADR-0006).
/// </summary>
public sealed record RoutingRequest(
    string Question,
    IReadOnlyList<RetrievedChunk> Chunks,
    bool IsBatch,
    bool LocalHealthy,
    bool HostedQuotaAvailable,
    bool PreviousAnswerUnsupported = false);
