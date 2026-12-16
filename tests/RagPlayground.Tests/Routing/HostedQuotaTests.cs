using RagPlayground.Infrastructure.Ai;

namespace RagPlayground.Tests.Routing;

public class HostedQuotaTests
{
    private DateTimeOffset _now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private HostedQuota Quota(int limit) => new(limit, () => _now);

    [Fact]
    public void Available_UntilTheDailyLimitIsReached()
    {
        var q = Quota(2);

        Assert.True(q.Available);
        q.Record();
        Assert.True(q.Available);
        q.Record();
        Assert.False(q.Available);
    }

    [Fact]
    public void Resets_AtMidnightPacific_Approximated_AsUtcMinus8()
    {
        var q = Quota(1);
        _now = new DateTimeOffset(2026, 12, 16, 7, 30, 0, TimeSpan.Zero);   // 23:30 Pacific on the 15th
        q.Record();
        Assert.False(q.Available);

        _now = new DateTimeOffset(2026, 12, 16, 7, 59, 0, TimeSpan.Zero);   // still the 15th in Pacific
        Assert.False(q.Available);

        _now = new DateTimeOffset(2026, 12, 16, 8, 1, 0, TimeSpan.Zero);    // 00:01 Pacific on the 16th
        Assert.True(q.Available);
    }

    [Fact]
    public void ZeroLimit_MeansNeverAvailable() => Assert.False(Quota(0).Available);

    [Fact]
    public void NegativeLimit_IsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Quota(-1));

    [Fact]
    public async Task Record_IsThreadSafe()
    {
        var q = Quota(1000);

        await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() => { for (var i = 0; i < 10; i++) q.Record(); })));

        Assert.Equal(1000, q.UsedToday);
        Assert.False(q.Available);
    }
}
