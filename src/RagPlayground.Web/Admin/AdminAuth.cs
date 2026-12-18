using System.Security.Cryptography;
using System.Text;

namespace RagPlayground.Web.Admin;

public sealed record SignInResult(string? Token, bool RateLimited);

/// <summary>
/// Tek bir yönetici parolası (ADR-0011; yalnızca localhost için yeterli, başka bir şey için değil). Parola yapılandırmadan gelir
/// (<c>RAG_Admin__Password</c>); boşsa yönetim kapalıdır. Parola sabit zamanlı karşılaştırılır. Oturum belirteci rastgele 32 bayttır,
/// bellekte yalnızca özeti tutulur, 2 saat geçerlidir. Bir dakikada 5 yanlış denemeden sonra giriş (doğru parola dahil) kilitlenir.
/// </summary>
public sealed class AdminAuth(string? password, TimeProvider time)
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(2);

    private readonly object _gate = new();
    private readonly Queue<DateTimeOffset> _failures = new();
    private readonly Dictionary<string, DateTimeOffset> _sessions = new();

    public bool Enabled => !string.IsNullOrWhiteSpace(password);

    public SignInResult SignIn(string candidate)
    {
        if (!Enabled) return new SignInResult(null, false);
        var now = time.GetUtcNow();
        lock (_gate)
        {
            while (_failures.Count > 0 && now - _failures.Peek() >= FailureWindow) _failures.Dequeue();
            if (_failures.Count >= MaxFailures) return new SignInResult(null, true);

            var same = CryptographicOperations.FixedTimeEquals(Hash(candidate ?? ""), Hash(password!));
            if (!same)
            {
                _failures.Enqueue(now);
                return new SignInResult(null, false);
            }

            _failures.Clear();
            var token = Base64Url(RandomNumberGenerator.GetBytes(32));
            _sessions[Key(token)] = now + SessionLifetime;
            return new SignInResult(token, false);
        }
    }

    public bool IsValid(string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        var now = time.GetUtcNow();
        lock (_gate)
        {
            var key = Key(token);
            if (!_sessions.TryGetValue(key, out var expires)) return false;
            if (now >= expires) { _sessions.Remove(key); return false; }
            return true;
        }
    }

    public void Revoke(string? token)
    {
        if (string.IsNullOrEmpty(token)) return;
        lock (_gate) _sessions.Remove(Key(token));
    }

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
    private static string Key(string token) => Convert.ToHexString(Hash(token));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
