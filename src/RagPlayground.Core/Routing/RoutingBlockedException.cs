namespace RagPlayground.Core.Routing;

/// <summary>
/// Yönlendirme hiçbir modele izin vermedi (örneğin gizli içerik var ve yerel model çalışmıyor). İsteğin sessizce
/// başka bir modele gitmemesi için istisna olarak fırlatılır. <see cref="InvalidOperationException"/> olduğu için CLI tek satırlık hata gösterir.
/// </summary>
public sealed class RoutingBlockedException(string reasonCode, string message) : InvalidOperationException(message)
{
    public string ReasonCode { get; } = reasonCode;
}
