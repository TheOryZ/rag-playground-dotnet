using RagPlayground.Core.Answering;
using RagPlayground.Core.Models;

namespace RagPlayground.Core.Routing;

/// <summary>
/// Sohbet modelini seçen, yan etkisiz kural motoru (ADR-0003, kural 1-6; kural 7 ertelendi). Kurallar sırayla değerlendirilir,
/// ilk eşleşen kazanır. Sıra güvenliği garanti eder: gizlilik sağlık kontrolünden ÖNCE gelir, bu yüzden yerel model
/// çalışmasa bile gizli içerik dışarı çıkmaz. Kural 2 (embedding her zaman yerel) burada değil, embedding istemcisinin
/// kaydında uygulanır.
/// Bilinen sınırlar: gizlilik yalnızca getirilen parçaların kategori/kaynağına bakar; sorunun kendisindeki kişisel veri
/// algılanmaz. Dil tespiti <see cref="LanguageDetector"/> ile Türkçe/diğer ayrımıdır. Araç çağrısı henüz yok, bu yüzden
/// kural 6'nın o kısmı uygulanmaz.
/// </summary>
public sealed class ModelRouter
{
    private readonly RoutingOptions _o;
    private readonly HashSet<string> _categories;
    private readonly HashSet<string> _sources;

    public ModelRouter(RoutingOptions options)
    {
        if (options.MultiDocumentSources < 2) throw new ArgumentOutOfRangeException(nameof(options), "MultiDocumentSources must be at least 2.");
        if (options.MaxLocalContextChars < 1) throw new ArgumentOutOfRangeException(nameof(options), "MaxLocalContextChars must be positive.");
        if (options.StrongMatchScore is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(options), "StrongMatchScore must be between 0 and 1.");
        _o = options;
        _categories = new HashSet<string>(options.ConfidentialCategories.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        _sources = new HashSet<string>(options.ConfidentialSources.Select(Normalize), StringComparer.OrdinalIgnoreCase);
    }

    public RoutingDecision Decide(RoutingRequest r)
    {
        // 1. Sensitivity (before health: confidential data never leaves, even if the local model is down)
        if (r.Chunks.Any(c => IsConfidential(c.Chunk)))
            return r.LocalHealthy
                ? new RoutingDecision(ModelTarget.Local, "SENSITIVE_LOCAL")
                : new RoutingDecision(ModelTarget.Local, "LOCAL_UNAVAILABLE_BLOCKED", Blocked: true);

        // 3. Provider health and quota
        if (!r.LocalHealthy)
            return r.HostedQuotaAvailable
                ? new RoutingDecision(ModelTarget.Hosted, "FALLBACK_HOSTED")
                : new RoutingDecision(ModelTarget.Local, "NO_PROVIDER_AVAILABLE", Blocked: true);
        if (!r.HostedQuotaAvailable)
            return new RoutingDecision(ModelTarget.Local, "QUOTA_LOCAL");

        // 4. Batch or background work: nobody is waiting
        if (r.IsBatch)
            return new RoutingDecision(ModelTarget.Local, "BATCH_LOCAL");

        // 5. Language
        if (_o.NonEnglishToHosted && LanguageDetector.Detect(r.Question) != "en")
            return new RoutingDecision(ModelTarget.Hosted, "LANGUAGE_HOSTED");

        // 6. Complexity
        if (r.Chunks.Count == 0)
            return new RoutingDecision(ModelTarget.Local, "NO_CONTEXT_LOCAL");
        var distinctSources = r.Chunks.Select(c => c.Chunk.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var contextChars = r.Chunks.Sum(c => c.Chunk.Content.Length);
        if (distinctSources >= _o.MultiDocumentSources || contextChars > _o.MaxLocalContextChars)
            return new RoutingDecision(ModelTarget.Hosted, "COMPLEX_HOSTED");
        if (r.Chunks.Max(c => c.Score) < _o.StrongMatchScore)
            return new RoutingDecision(ModelTarget.Hosted, "WEAK_MATCH_HOSTED");
        return new RoutingDecision(ModelTarget.Local, "SIMPLE_LOCAL");
    }

    private bool IsConfidential(Chunk c) =>
        _categories.Contains(Normalize(c.Category)) || _sources.Contains(Normalize(c.SourcePath));

    private static string Normalize(string s) => s.Trim().Replace('\\', '/');
}
