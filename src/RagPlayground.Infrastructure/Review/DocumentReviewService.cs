using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using RagPlayground.Core.Ingestion;
using RagPlayground.Infrastructure.Review.Workflow;

namespace RagPlayground.Infrastructure.Review;

/// <summary>
/// Yüklenen belge için inceleme kapısı (ADR-0011), bir MAF iş akışı olarak: oku ve tara, temizse kaydet, şüpheliyse
/// <c>RequestPort</c> ile insana sor ve dur. Bekleyen istek kontrol noktasında dosyaya yazılır (<c>&lt;root&gt;/.checkpoints</c>),
/// sunucu yeniden başlasa da karar sonradan gelebilir. Güvenli taraf: kontrol noktası yok/bozuksa belge KAYDEDİLMEZ (Held).
/// </summary>
public sealed class DocumentReviewService : IDocumentReviewService
{
    private readonly string _root;
    private readonly UploadStaging _staging;
    private readonly ReviewRecordStore _records;
    private readonly ReviewEnvironment _env;
    private readonly SemaphoreSlim _decisionGate = new(1, 1);

    public DocumentReviewService(string root, long maxBytes, IngestionService ingestion, IReadOnlyList<IDocumentExtractor> extractors)
    {
        _root = root;
        _staging = new UploadStaging(root, maxBytes);
        _records = new ReviewRecordStore(root);
        _env = new ReviewEnvironment(root, ingestion, extractors, _records);
    }

    private string CheckpointDirectory => Path.Combine(_root, ".checkpoints");

    private (FileSystemJsonCheckpointStore Store, CheckpointManager Manager) OpenCheckpoints()
    {
        var store = new FileSystemJsonCheckpointStore(Directory.CreateDirectory(CheckpointDirectory));
        return (store, CheckpointManager.CreateJson(store, new JsonSerializerOptions()));
    }

    public async Task<ReviewOutcome> SubmitAsync(Stream content, string originalName, CancellationToken ct)
    {
        var staged = await _staging.StageAsync(content, originalName, ct);
        // Başlangıç durumu güvenli taraftır: iş akışı bitmezse belge "Held" kalır, kaydedilmiş sayılmaz.
        _records.Save(new ReviewRecord(staged.Id, staged.Label, staged.Extension, staged.StagedPath, ReviewStatus.Held,
            [], 0, "The review did not finish."));

        FileSystemJsonCheckpointStore? store = null;
        try
        {
            CheckpointManager manager;
            (store, manager) = OpenCheckpoints();
            await using var run = await InProcessExecution.RunStreamingAsync(
                ReviewWorkflow.Build(_env), new ReviewInput(staged.Id), manager, staged.Id.ToString("N"), ct);
            return await CompleteAsync(staged.Id, run, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Hold(staged.Id, "The review failed: " + ex.Message);
        }
        finally { store?.Dispose(); }
    }

    public Task<IReadOnlyList<PendingReview>> ListPendingAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PendingReview>>(_records.List()
            .Where(r => r.Status == ReviewStatus.Pending)
            .Select(r => new PendingReview(r.Id, r.Label, r.Signals))
            .ToList());

    public async Task<ReviewOutcome> DecideAsync(Guid id, ReviewDecision decision, CancellationToken ct)
    {
        await _decisionGate.WaitAsync(ct);
        try
        {
            var record = _records.Load(id) ?? throw new ReviewNotFoundException(id);
            if (record.Status != ReviewStatus.Pending) throw new ReviewAlreadyDecidedException(id, record.Status);

            FileSystemJsonCheckpointStore? store = null;
            try
            {
                // Bozuk bir kontrol noktası klasörü depoyu açarken bile hata verebilir: bu da "kaydetme" değil "tut" demektir.
                CheckpointManager manager;
                (store, manager) = OpenCheckpoints();
                var checkpoint = await manager.GetLatestCheckpointAsync(id.ToString("N"), ct);
                if (checkpoint is null) return Hold(id, "The saved review state was not found; the document was not stored.");

                await using var run = await InProcessExecution.ResumeStreamingAsync(ReviewWorkflow.Build(_env), checkpoint, manager, ct);
                var seen = await WatchAsync(run, ct);
                if (seen.Request is null) return Hold(id, "The saved review state has no pending question; the document was not stored.");

                await run.SendResponseAsync(seen.Request.Request.CreateResponse(new ReviewAnswer(id, decision)));
                return await CompleteAsync(id, run, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Hold(id, "The saved review state could not be used; the document was not stored (" + ex.GetType().Name + ").");
            }
            finally { store?.Dispose(); }
        }
        finally { _decisionGate.Release(); }
    }

    private sealed record Seen(ReviewResult? Result, RequestInfoEvent? Request, string? Error);

    private static async Task<Seen> WatchAsync(StreamingRun run, CancellationToken ct)
    {
        ReviewResult? result = null;
        RequestInfoEvent? request = null;
        string? error = null;
        await foreach (var evt in run.WatchStreamAsync(blockOnPendingRequest: false, ct))
        {
            switch (evt)
            {
                case WorkflowOutputEvent output when output.Data is ReviewResult r: result = r; break;
                case RequestInfoEvent r: request = r; break;
                case WorkflowErrorEvent e: error = "Workflow error: " + e.Data; break;
                case ExecutorFailedEvent f: error = "Step failed: " + f.Data; break;
            }
        }
        return new Seen(result, request, error);
    }

    private async Task<ReviewOutcome> CompleteAsync(Guid id, StreamingRun run, CancellationToken ct)
    {
        var seen = await WatchAsync(run, ct);
        var record = _records.Load(id) ?? throw new InvalidOperationException("The review record is missing.");

        if (seen.Error is not null) return Hold(id, seen.Error);
        if (seen.Result is { } result)
            return new ReviewOutcome(id, result.Status, record.Label, result.Chunks, result.Reason);

        if (seen.Request?.Request.TryGetDataAs<ReviewRequest>(out var question) == true && question is not null)
        {
            _records.Save(record with { Status = ReviewStatus.Pending, Signals = question.Signals, Reason = null });
            return new ReviewOutcome(id, ReviewStatus.Pending, record.Label, 0, null);
        }
        return Hold(id, "The review ended without a result; the document was not stored.");
    }

    private ReviewOutcome Hold(Guid id, string reason)
    {
        var record = _records.Load(id);
        if (record is not null) _records.Save(record with { Status = ReviewStatus.Held, Reason = reason });
        return new ReviewOutcome(id, ReviewStatus.Held, record?.Label ?? "document", 0, reason);
    }
}
