using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace RagPlayground.Tests.Web;

public sealed class AdminEndpointsTests
{
    private const string Password = "test-admin-password-123";
    private const string Clean = "# Parcel lockers\n\nParcels can be collected at the depot desk between 08:00 and 18:00.\n";
    private const string Sensitive = "# Pay\n\nBand 4 salary: 68,000 EUR per year for senior drivers.\n";

    private static async Task<HttpClient> SignedIn(WebFactory factory)
    {
        var client = factory.CreateClient();
        var login = new HttpRequestMessage(HttpMethod.Post, "/api/admin/login") { Content = JsonContent.Create(new { password = Password }) };
        login.Headers.Add("X-Rag-Admin", "1");
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(login)).StatusCode);
        return client;
    }

    private static HttpRequestMessage Upload(string fileName, byte[] bytes, bool csrf = true)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", fileName } };
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/documents") { Content = form };
        if (csrf) request.Headers.Add("X-Rag-Admin", "1");
        return request;
    }

    private static HttpRequestMessage Decide(Guid id, string decision)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/reviews/{id}/decision") { Content = JsonContent.Create(new { decision }) };
        request.Headers.Add("X-Rag-Admin", "1");
        return request;
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Upload_Clean_ReturnsStored()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);

        var response = await client.SendAsync(Upload("lockers.md", Utf8(Clean)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await Json(response);
        Assert.Equal("Stored", json.GetProperty("status").GetString());
        Assert.Equal("lockers", json.GetProperty("label").GetString());
        Assert.True(json.GetProperty("chunks").GetInt32() > 0);
        Assert.NotEmpty(factory.Chunks.Chunks);
    }

    [Fact]
    public async Task Upload_Sensitive_ReturnsPending_AndStoresNothing_UntilDecided()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);

        var json = await Json(await client.SendAsync(Upload("pay.md", Utf8(Sensitive))));

        Assert.Equal("Pending", json.GetProperty("status").GetString());
        Assert.Empty(factory.Chunks.Chunks);

        var pending = await Json(await client.GetAsync("/api/admin/reviews"));
        var item = Assert.Single(pending.EnumerateArray());
        Assert.Equal(json.GetProperty("id").GetGuid(), item.GetProperty("id").GetGuid());
        Assert.Equal("salary-amount", item.GetProperty("signals")[0].GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("confidential", true)]
    [InlineData("asIs", false)]
    public async Task Decision_StoresWithTheChosenConfidentiality(string decision, bool confidential)
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);
        var id = (await Json(await client.SendAsync(Upload("pay.md", Utf8(Sensitive))))).GetProperty("id").GetGuid();

        var response = await client.SendAsync(Decide(id, decision));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Stored", (await Json(response)).GetProperty("status").GetString());
        Assert.All(factory.Chunks.Chunks.Values, c => Assert.Equal(confidential, c.Confidential));
        Assert.Empty((await Json(await client.GetAsync("/api/admin/reviews"))).EnumerateArray());
    }

    [Fact]
    public async Task Decision_Reject_StoresNothing()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);
        var id = (await Json(await client.SendAsync(Upload("pay.md", Utf8(Sensitive))))).GetProperty("id").GetGuid();

        var json = await Json(await client.SendAsync(Decide(id, "reject")));

        Assert.Equal("Rejected", json.GetProperty("status").GetString());
        Assert.Empty(factory.Chunks.Chunks);
    }

    [Fact]
    public async Task Decision_UnknownId_Is404_BadValue_Is400_Twice_Is409()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Decide(Guid.NewGuid(), "asIs"))).StatusCode);

        var id = (await Json(await client.SendAsync(Upload("pay.md", Utf8(Sensitive))))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Decide(id, "maybe"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Decide(id, "confidential"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(Decide(id, "asIs"))).StatusCode);
    }

    [Theory]
    [InlineData("tool.exe")]
    [InlineData("report.md.exe")]
    [InlineData("notes.txt")]
    public async Task Upload_BadExtension_Is400_AndNothingIsStaged(string name)
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);

        var response = await client.SendAsync(Upload(name, Utf8("x")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(factory.Chunks.Chunks);
        Assert.False(Directory.Exists(Path.Combine(factory.UploadsRoot, "staging")) && Directory.EnumerateFiles(Path.Combine(factory.UploadsRoot, "staging")).Any());
    }

    [Fact]
    public async Task Upload_TooLarge_Is413()
    {
        using var factory = new WebFactory { AdminPassword = Password, MaxUploadBytes = 2000 };
        var client = await SignedIn(factory);

        var response = await client.SendAsync(Upload("big.md", new byte[5000]));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(factory.Chunks.Chunks);
    }

    [Theory]
    [InlineData(@"..\..\evil.md")]
    [InlineData("../../evil.md")]
    [InlineData("/etc/evil.md")]
    public async Task Upload_TraversalName_StaysInsideTheUploadsFolder(string name)
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);

        var json = await Json(await client.SendAsync(Upload(name, Utf8(Clean))));

        Assert.Equal("evil", json.GetProperty("label").GetString());
        var parent = Directory.GetParent(factory.UploadsRoot)!.FullName;
        Assert.Empty(Directory.EnumerateFiles(parent, "evil*", SearchOption.TopDirectoryOnly));
        Assert.All(Directory.EnumerateFiles(factory.UploadsRoot, "*", SearchOption.AllDirectories),
            f => Assert.StartsWith(Path.GetFullPath(factory.UploadsRoot), Path.GetFullPath(f)));
    }

    [Fact]
    public async Task Upload_UnreadableDocument_ReturnsHeldWithAReason_NotAServerError()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);

        var response = await client.SendAsync(Upload("broken.docx", Utf8("not a word file")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await Json(response);
        Assert.Equal("Held", json.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("reason").GetString()));
        Assert.Empty(factory.Chunks.Chunks);
    }

    [Fact]
    public async Task Upload_WithoutAFile_Is400()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/documents")
        {
            Content = new MultipartFormDataContent { { new StringContent("hello"), "note" } }
        };
        request.Headers.Add("X-Rag-Admin", "1");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Upload_WithoutTheCsrfHeader_Is403()
    {
        using var factory = new WebFactory { AdminPassword = Password };
        var client = await SignedIn(factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Upload("a.md", Utf8(Clean), csrf: false))).StatusCode);
        Assert.Empty(factory.Chunks.Chunks);
    }

    [Fact]
    public async Task AllAdminRoutes_RequireAuth_AndAreClosedWithoutAPassword()
    {
        using (var open = new WebFactory { AdminPassword = Password })
        {
            var client = open.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/reviews")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Upload("a.md", Utf8(Clean)))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Decide(Guid.NewGuid(), "asIs"))).StatusCode);
            Assert.Empty(open.Chunks.Chunks);
        }

        using var closed = new WebFactory();
        var noPassword = closed.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await noPassword.GetAsync("/api/admin/reviews")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await noPassword.SendAsync(Upload("a.md", Utf8(Clean)))).StatusCode);
    }

    [Fact]
    public async Task AdminPage_IsServed_AndLoadsOnlyOwnScripts()
    {
        using var factory = new WebFactory();
        var html = await factory.CreateClient().GetStringAsync("/admin.html");
        Assert.Contains("id=\"upload-form\"", html);
        Assert.Contains("src=\"/admin.js\"", html);
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("onclick=", html);
    }
}
