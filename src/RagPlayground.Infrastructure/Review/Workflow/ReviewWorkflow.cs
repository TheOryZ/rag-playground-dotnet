using Microsoft.Agents.AI.Workflows;
using RagPlayground.Core.Ingestion;
using RagPlayground.Core.Review;

namespace RagPlayground.Infrastructure.Review.Workflow;

// Mesajlar (kontrol noktasına JSON olarak yazılır; yalnızca düz kayıtlar).
internal sealed record ReviewInput(Guid Id);
internal sealed record ScanReport(Guid Id, IReadOnlyList<SensitivitySignal> Signals, bool AlreadyConfidential, string? ReadError);
internal sealed record ReviewRequest(Guid Id, string Label, IReadOnlyList<SensitivitySignal> Signals);
internal sealed record ReviewAnswer(Guid Id, ReviewDecision Decision);
internal sealed record ReviewResult(Guid Id, ReviewStatus Status, int Chunks, string? Reason);

/// <summary>Düğümlerin paylaştığı bağımlılıklar (kök klasör, alım hizmeti, çıkarıcılar, kayıtlar).</summary>
internal sealed class ReviewEnvironment(string root, IngestionService ingestion, IReadOnlyList<IDocumentExtractor> extractors, ReviewRecordStore records)
{
    public string Root { get; } = root;
    public IngestionService Ingestion { get; } = ingestion;
    public ReviewRecordStore Records { get; } = records;

    /// <summary>Taramak için metin ve belgenin kendi gizlilik işareti (markdown: üst bilgi bloğu). Okunamazsa istisna fırlatır.</summary>
    public (string Text, bool Confidential) ReadText(string path)
    {
        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            var (body, confidential) = FrontMatter.Parse(File.ReadAllText(path), Path.GetFileName(path));
            return (body, confidential);
        }
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var extractor = extractors.FirstOrDefault(e => e.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No reader for {extension} files.");
        return (extractor.Extract(path), false);
    }
}

internal sealed class ReadAndScan(ReviewEnvironment env) : Executor<ReviewInput, ScanReport>("read-and-scan")
{
    public override ValueTask<ScanReport> HandleAsync(ReviewInput input, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var record = env.Records.Load(input.Id) ?? throw new InvalidOperationException("The review record is missing.");
        try
        {
            var (text, confidential) = env.ReadText(record.StagedPath);
            return ValueTask.FromResult(new ScanReport(input.Id, SensitivityScanner.Scan(text).Signals, confidential, null));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Güvenli taraf: okunamayan belge kaydedilmez, tutulur (Hold).
            return ValueTask.FromResult(new ScanReport(input.Id, [], false, "Could not read this file: " + ex.Message));
        }
    }
}

internal sealed class AutoApprove() : Executor<ScanReport, ReviewAnswer>("auto-approve")
{
    public override ValueTask<ReviewAnswer> HandleAsync(ScanReport report, IWorkflowContext context, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(new ReviewAnswer(report.Id, ReviewDecision.StoreAsIs));
}

internal sealed class ToRequest(ReviewEnvironment env) : Executor<ScanReport, ReviewRequest>("to-request")
{
    public override ValueTask<ReviewRequest> HandleAsync(ScanReport report, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var record = env.Records.Load(report.Id) ?? throw new InvalidOperationException("The review record is missing.");
        return ValueTask.FromResult(new ReviewRequest(report.Id, record.Label, report.Signals));
    }
}

internal sealed class Hold(ReviewEnvironment env) : Executor<ScanReport>("hold")
{
    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) => base.ConfigureProtocol(protocolBuilder).YieldsOutput<ReviewResult>();

    public override async ValueTask HandleAsync(ScanReport report, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var record = env.Records.Load(report.Id)!;
        TryDelete(record.StagedPath);
        env.Records.Save(record with { Status = ReviewStatus.Held, Reason = report.ReadError });
        await context.YieldOutputAsync(new ReviewResult(report.Id, ReviewStatus.Held, 0, report.ReadError), cancellationToken);
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}

internal sealed class Apply(ReviewEnvironment env) : Executor<ReviewAnswer>("apply")
{
    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) => base.ConfigureProtocol(protocolBuilder).YieldsOutput<ReviewResult>();

    public override async ValueTask HandleAsync(ReviewAnswer answer, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var record = env.Records.Load(answer.Id) ?? throw new InvalidOperationException("The review record is missing.");
        ReviewResult result;
        try { result = await ApplyAsync(record, answer.Decision, cancellationToken); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Güvenli taraf: alım ya da işaretleme başarısızsa belge "kaydedildi" sayılmaz.
            env.Records.Save(record with { Status = ReviewStatus.Held, Reason = "Storing failed: " + ex.Message });
            result = new ReviewResult(answer.Id, ReviewStatus.Held, 0, "Storing failed: " + ex.Message);
        }
        await context.YieldOutputAsync(result, cancellationToken);
    }

    private async Task<ReviewResult> ApplyAsync(ReviewRecord record, ReviewDecision decision, CancellationToken ct)
    {
        if (decision == ReviewDecision.Reject)
        {
            File.Delete(record.StagedPath);
            env.Records.Save(record with { Status = ReviewStatus.Rejected, Reason = "Rejected by the reviewer." });
            return new ReviewResult(record.Id, ReviewStatus.Rejected, 0, "Rejected by the reviewer.");
        }

        if (decision == ReviewDecision.MarkConfidential) ConfidentialityMarker.MarkConfidential(record.StagedPath);

        // Yalnızca bu belgeyi içeren geçici bir kökte alım yap: parça sayısı bu belgeye aittir; kaynak yolu "uploads/<ad>" olur.
        var workRoot = Path.Combine(env.Root, "work", record.Id.ToString("N"));
        var workUploads = Path.Combine(workRoot, "uploads");
        Directory.CreateDirectory(workUploads);
        var name = Path.GetFileName(record.StagedPath);
        MoveWithSidecar(record.StagedPath, Path.Combine(workUploads, name));

        var ingested = await env.Ingestion.IngestAsync(workRoot, ct);

        var approved = Path.Combine(env.Root, "approved", "uploads");
        Directory.CreateDirectory(approved);
        MoveWithSidecar(Path.Combine(workUploads, name), Path.Combine(approved, name));
        Directory.Delete(workRoot, recursive: true);

        env.Records.Save(record with { Status = ReviewStatus.Stored, Chunks = ingested.Chunks, Reason = null });
        return new ReviewResult(record.Id, ReviewStatus.Stored, ingested.Chunks, null);
    }

    private static void MoveWithSidecar(string from, string to)
    {
        File.Move(from, to);
        if (File.Exists(from + ".meta")) File.Move(from + ".meta", to + ".meta");
    }
}

internal static class ReviewWorkflow
{
    /// <summary>Düğüm kimlikleri sabittir: kontrol noktasından devam eden yeni örnek aynı topolojiyi ve kimlikleri kullanmalıdır.</summary>
    public static Microsoft.Agents.AI.Workflows.Workflow Build(ReviewEnvironment env)
    {
        var read = new ReadAndScan(env);
        var hold = new Hold(env);
        var auto = new AutoApprove();
        var toRequest = new ToRequest(env);
        var port = RequestPort.Create<ReviewRequest, ReviewAnswer>("review");
        var apply = new Apply(env);

        var builder = new WorkflowBuilder(read);
        builder.AddEdge<ScanReport>(read, hold, r => r.ReadError is not null);
        builder.AddEdge<ScanReport>(read, auto, r => r.ReadError is null && (r.AlreadyConfidential || r.Signals.Count == 0));
        builder.AddEdge<ScanReport>(read, toRequest, r => r.ReadError is null && !r.AlreadyConfidential && r.Signals.Count > 0);
        builder.AddEdge(toRequest, port);
        builder.AddEdge(port, apply);
        builder.AddEdge(auto, apply);
        builder.WithOutputFrom(hold, apply);
        return builder.Build();
    }
}
