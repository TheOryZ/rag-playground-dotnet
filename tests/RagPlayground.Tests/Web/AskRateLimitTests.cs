using System.Net;
using System.Net.Http.Json;

namespace RagPlayground.Tests.Web;

/// <summary>OWASP LLM06 (Unbounded Consumption): her soru model çağrısı demek; dakikalık bir sınır olmadan bir döngü yerel modeli ve bulut kotasını tüketir.</summary>
public sealed class AskRateLimitTests
{
    private static Task<HttpResponseMessage> Ask(HttpClient client) =>
        client.PostAsJsonAsync("/api/ask", new { question = "Where can I collect my parcel?" });

    [Fact]
    public async Task AfterTheLimit_AskIs429_AndTheModelIsNotCalledAgain()
    {
        using var factory = new WebFactory { AskPerMinute = 3 };
        var client = factory.CreateClient();

        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Ask(client)).StatusCode);
        var limited = await Ask(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(3, factory.Questions.Calls);
        Assert.True(limited.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task TheLimit_DoesNotApplyToStaticPagesOrAdminSignIn()
    {
        using var factory = new WebFactory { AskPerMinute = 1, AdminPassword = "pw-for-this-test" };
        var client = factory.CreateClient();
        await Ask(client);
        await Ask(client);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/session")).StatusCode);
    }

    [Fact]
    public async Task ByDefault_NormalUseIsNotBlocked()
    {
        using var factory = new WebFactory();
        var client = factory.CreateClient();
        for (var i = 0; i < 10; i++) Assert.Equal(HttpStatusCode.OK, (await Ask(client)).StatusCode);
    }
}
