namespace RagPlayground.Infrastructure.Ai;

/// <summary>
/// Bulut modeli için süreç içi günlük istek sayacı. Google ücretsiz katman kotaları gece yarısı Pasifik saatinde sıfırlanır;
/// burada Pasifik saati UTC-8 olarak yaklaşıklanır (yaz saatinde bir saat sapar). Sayaç yalnızca çalışan sürece aittir:
/// kısa ömürlü bir CLI çağrısı sayacı her seferinde sıfırdan başlatır, bu yüzden asıl koruma sağlayıcının 429 hatasıdır
/// (bulut hata verirse yerel modele dönülür). Sayaç, uzun çalışan bir uygulamada (ileride web arayüzü) anlamlıdır.
/// Limit 0 ise bulut hiç kullanılmaz.
/// </summary>
public sealed class HostedQuota
{
    private static readonly TimeSpan PacificApprox = TimeSpan.FromHours(-8);

    private readonly int _limit;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _gate = new();
    private DateOnly _day;
    private int _used;

    public HostedQuota(int dailyLimit, Func<DateTimeOffset>? clock = null)
    {
        if (dailyLimit < 0) throw new ArgumentOutOfRangeException(nameof(dailyLimit), "The daily limit cannot be negative.");
        _limit = dailyLimit;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _day = Today();
    }

    public bool Available { get { lock (_gate) { Roll(); return _used < _limit; } } }

    public int UsedToday { get { lock (_gate) { Roll(); return _used; } } }

    public void Record() { lock (_gate) { Roll(); _used++; } }

    private DateOnly Today() => DateOnly.FromDateTime(_clock().ToOffset(PacificApprox).DateTime);

    private void Roll()
    {
        var today = Today();
        if (today == _day) return;
        _day = today;
        _used = 0;
    }
}
