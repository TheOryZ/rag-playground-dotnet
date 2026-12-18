namespace RagPlayground.Web;

public static class WebSettings
{
    public const string DefaultUrl = "http://127.0.0.1:5088";
    private static readonly HashSet<string> Loopback = new(StringComparer.OrdinalIgnoreCase) { "127.0.0.1", "localhost", "[::1]", "::1" };

    /// <summary>
    /// Sunucunun dinleyeceği adresler (<c>Web:Urls</c>, ';' ile ayrılmış). YALNIZCA loopback kabul edilir (ADR-0011):
    /// "0.0.0.0", "*", "+" ya da bir ağ adresi başlangıçta hata verir, sessizce dışarı açılmaz.
    /// </summary>
    public static IReadOnlyList<string> ResolveUrls(IConfiguration configuration)
    {
        var raw = configuration["Web:Urls"];
        var urls = string.IsNullOrWhiteSpace(raw) ? [DefaultUrl] : raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var url in urls)
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Loopback.Contains(uri.Host))
                throw new InvalidOperationException($"Web:Urls must only contain loopback addresses (127.0.0.1, localhost, [::1]); got '{url}'.");
        return urls;
    }

    /// <summary>İstekteki Host başlığı (port hariç) loopback mi? Başka bir ad (DNS rebinding) reddedilir.</summary>
    public static bool IsLoopbackHost(HostString host) => Loopback.Contains(host.Host);
}
