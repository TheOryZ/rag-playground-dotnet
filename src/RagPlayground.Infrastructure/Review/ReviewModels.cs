using RagPlayground.Core.Review;

namespace RagPlayground.Infrastructure.Review;

public enum ReviewDecision { MarkConfidential, StoreAsIs, Reject }

public enum ReviewStatus { Stored, Pending, Rejected, Held }

public sealed record PendingReview(Guid Id, string Label, IReadOnlyList<SensitivitySignal> Signals);

/// <param name="Chunks">Kaydedilen parça sayısı (yalnızca <see cref="ReviewStatus.Stored"/> için sıfırdan büyük).</param>
/// <param name="Reason">"Held" ve "Rejected" için açıklama.</param>
public sealed record ReviewOutcome(Guid Id, ReviewStatus Status, string Label, int Chunks, string? Reason);

/// <summary>Yüklenen belgenin inceleme kapısı (ADR-0011): tara, şüpheliyse insana sor, sonra kaydet.</summary>
public interface IDocumentReviewService
{
    Task<ReviewOutcome> SubmitAsync(Stream content, string originalName, CancellationToken ct);
    Task<IReadOnlyList<PendingReview>> ListPendingAsync(CancellationToken ct);
    Task<ReviewOutcome> DecideAsync(Guid id, ReviewDecision decision, CancellationToken ct);
}

public sealed class ReviewNotFoundException(Guid id) : Exception($"There is no review with id {id}.");

public sealed class ReviewAlreadyDecidedException(Guid id, ReviewStatus status)
    : Exception($"Review {id} is not waiting for a decision (status: {status}).");
