using System.Net;
using System.Net.Http.Json;
using RagPlayground.Web.Admin;

namespace RagPlayground.Tests.Web;

public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

public sealed class AdminAuthUnitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RightPassword_GivesAToken_ThatIsValid_UntilItExpiresAfterTwoHours()
    {
        var time = new ManualTimeProvider(T0);
        var auth = new AdminAuth("correct horse", time);

        var result = auth.SignIn("correct horse");
        Assert.NotNull(result.Token);
        Assert.True(auth.IsValid(result.Token));

        time.Advance(TimeSpan.FromMinutes(119));
        Assert.True(auth.IsValid(result.Token));
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.False(auth.IsValid(result.Token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("wrong")]
    [InlineData("correct horse ")]
    [InlineData("correct horsE")]
    [InlineData("a much longer wrong password than the right one")]
    public void WrongPassword_GivesNoToken(string attempt)
    {
        var auth = new AdminAuth("correct horse", new ManualTimeProvider(T0));
        Assert.Null(auth.SignIn(attempt).Token);
    }

    [Fact]
    public void FiveWrongAttemptsInAMinute_LockSignIn_EvenForTheRightPassword_ThenItRecovers()
    {
        var time = new ManualTimeProvider(T0);
        var auth = new AdminAuth("pw", time);
        for (var i = 0; i < 5; i++) Assert.False(auth.SignIn("nope").RateLimited);

        var locked = auth.SignIn("pw");
        Assert.True(locked.RateLimited);
        Assert.Null(locked.Token);

        time.Advance(TimeSpan.FromSeconds(61));
        Assert.NotNull(auth.SignIn("pw").Token);
    }

    [Fact]
    public void Revoke_InvalidatesTheToken_AndUnknownTokensAreInvalid()
    {
        var auth = new AdminAuth("pw", new ManualTimeProvider(T0));
        var token = auth.SignIn("pw").Token!;
        auth.Revoke(token);
        Assert.False(auth.IsValid(token));
        Assert.False(auth.IsValid("made-up"));
        Assert.False(auth.IsValid(""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoPassword_MeansDisabled_AndNothingSignsIn(string? password)
    {
        var auth = new AdminAuth(password, new ManualTimeProvider(T0));
        Assert.False(auth.Enabled);
        Assert.Null(auth.SignIn(password ?? "").Token);
    }
}

public sealed class AdminAuthEndpointTests
{
    private const string Password = "test-admin-password-123";

    private static HttpRequestMessage Post(string url, object? body = null, bool csrf = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (csrf) request.Headers.Add("X-Rag-Admin", "1");
        return request;
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string password = Password) =>
        client.SendAsync(Post("/api/admin/login", new { password }));

    [Fact]
    public async Task NoPasswordConfigured_AllAdminEndpoints_Return503()
    {
        using var factory = new WebFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/admin/session")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Login(client, "anything")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.SendAsync(Post("/api/admin/logout"))).StatusCode);
    }

    [Fact]
    public async Task WrongPassword_Is401_AndSetsNoCookie()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var response = await Login(factory.CreateClient(), "wrong");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task RightPassword_SetsAnHttpOnlyStrictCookie_AndTheSessionWorks()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = factory.CreateClient();

        var login = await Login(client);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant();
        Assert.StartsWith("rag_admin=", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/", cookie);

        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/admin/session")).StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_WithoutCookie_Is401_AndAForgedCookieToo()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/session")).StatusCode);

        var forged = new HttpRequestMessage(HttpMethod.Get, "/api/admin/session");
        forged.Headers.Add("Cookie", "rag_admin=forged-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(forged)).StatusCode);
    }

    [Fact]
    public async Task PostWithoutTheCsrfHeader_Is403()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Post("/api/admin/login", new { password = Password }, csrf: false))).StatusCode);
        await Login(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Post("/api/admin/logout", csrf: false))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/api/admin/session")).StatusCode);
    }

    [Fact]
    public async Task Logout_InvalidatesTheToken_EvenIfTheCookieIsReplayed()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = factory.CreateClient();
        var login = await Login(client);
        var cookieHeader = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Post("/api/admin/logout"))).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/session")).StatusCode);
        var replay = new HttpRequestMessage(HttpMethod.Get, "/api/admin/session");
        replay.Headers.Add("Cookie", cookieHeader);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(replay)).StatusCode);
    }

    [Fact]
    public async Task ThePasswordNeverAppearsInAResponse()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = factory.CreateClient();

        var failed = await Login(client, Password + "x");
        var ok = await Login(client);

        foreach (var response in new[] { failed, ok })
        {
            var text = await response.Content.ReadAsStringAsync() + response.Headers;
            Assert.DoesNotContain(Password, text);
        }
    }

    [Fact]
    public async Task RepeatedWrongPasswords_AreLimited_With429()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = factory.CreateClient();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(client, "bad" + i)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(client)).StatusCode);
    }
}
