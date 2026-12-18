namespace RagPlayground.Core.Answering;

/// <summary>
/// Belge arama ve satış araçlarını birlikte kullanabilen ajan (tasarım 2026-12-18). Dönüş null ise ajan çalışamadı (model hatası, zaman aşımı,
/// döngü sınırı, boş soru); çağıran mevcut belge yoluna döner. İptal null'a çevrilmez, istisna olarak yayılır.
/// </summary>
public interface IQuestionAgent
{
    Task<Answer?> TryAnswerAsync(string question, CancellationToken ct);
}
