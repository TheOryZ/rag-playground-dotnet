namespace RagPlayground.Core.Routing;

/// <summary>
/// Yönlendirme sonucu. <paramref name="ReasonCode"/> her karar için loglanan sabit koddur (örneğin SENSITIVE_LOCAL).
/// <paramref name="Blocked"/> true ise hiçbir model kullanılamaz (örneğin gizli veri var ve yerel model çalışmıyor): istek reddedilmelidir.
/// </summary>
public sealed record RoutingDecision(ModelTarget Target, string ReasonCode, bool Blocked = false);
