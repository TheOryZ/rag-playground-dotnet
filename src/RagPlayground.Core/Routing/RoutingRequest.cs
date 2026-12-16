using RagPlayground.Core.Retrieval;

namespace RagPlayground.Core.Routing;

/// <summary>Yönlendirme kararı için gereken her şey. <paramref name="IsBatch"/>: yanıtı bekleyen bir kullanıcı yok.</summary>
public sealed record RoutingRequest(
    string Question,
    IReadOnlyList<RetrievedChunk> Chunks,
    bool IsBatch,
    bool LocalHealthy,
    bool HostedQuotaAvailable);
