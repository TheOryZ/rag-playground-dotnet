namespace RagPlayground.Core.Routing;

/// <summary>
/// Yönlendirme sonucu. <paramref name="ReasonCode"/> her karar için loglanan sabit koddur (örneğin SENSITIVE_LOCAL).
/// <paramref name="Blocked"/> true ise hiçbir model kullanılamaz (örneğin gizli veri var ve yerel model çalışmıyor): istek reddedilmelidir.
/// <paramref name="WithheldSources"/>: bulut modeline GİTMEYECEK gizli belgeler (yalnızca hedef bulutsa dolu olur); istek bu parçalar çıkarılarak gönderilir.
/// </summary>
public sealed record RoutingDecision(ModelTarget Target, string ReasonCode, bool Blocked = false, IReadOnlyList<string>? WithheldSources = null)
{
    public IReadOnlyList<string> WithheldSources { get; init; } = WithheldSources ?? [];

    public bool Equals(RoutingDecision? other) =>
        other is not null && Target == other.Target && ReasonCode == other.ReasonCode && Blocked == other.Blocked
        && WithheldSources.SequenceEqual(other.WithheldSources);

    public override int GetHashCode() => HashCode.Combine(Target, ReasonCode, Blocked, WithheldSources.Count);
}
