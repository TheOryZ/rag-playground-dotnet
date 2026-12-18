using System.Text.Json;
using RagPlayground.Core.Review;

namespace RagPlayground.Infrastructure.Review;

/// <summary>Bir yüklemenin durumu (listeleme ve gösterim için). Gerçek bekleyen onay iş akışının kontrol noktasındadır.</summary>
internal sealed record ReviewRecord(
    Guid Id, string Label, string Extension, string StagedPath, ReviewStatus Status,
    IReadOnlyList<SensitivitySignal> Signals, int Chunks, string? Reason);

/// <summary><c>&lt;root&gt;/reviews/&lt;id&gt;.json</c> dosyaları. Yazma geçici dosya + taşıma ile yapılır.</summary>
internal sealed class ReviewRecordStore(string root)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private string Directory_ => Path.Combine(root, "reviews");
    private string PathOf(Guid id) => Path.Combine(Directory_, id.ToString("N") + ".json");

    public void Save(ReviewRecord record)
    {
        Directory.CreateDirectory(Directory_);
        var temp = PathOf(record.Id) + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(record, Options));
        File.Move(temp, PathOf(record.Id), overwrite: true);
    }

    public ReviewRecord? Load(Guid id)
    {
        var path = PathOf(id);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<ReviewRecord>(File.ReadAllText(path)); }
        catch (JsonException) { return null; }
    }

    public IReadOnlyList<ReviewRecord> List() =>
        !Directory.Exists(Directory_)
            ? []
            : Directory.EnumerateFiles(Directory_, "*.json")
                .Select(f => { try { return JsonSerializer.Deserialize<ReviewRecord>(File.ReadAllText(f)); } catch (JsonException) { return null; } })
                .Where(r => r is not null).Select(r => r!).ToList();
}
