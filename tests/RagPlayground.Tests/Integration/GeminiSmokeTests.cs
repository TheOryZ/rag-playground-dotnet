using Microsoft.Extensions.AI;
using RagPlayground.Infrastructure.Ai;

namespace RagPlayground.Tests.Integration;

/// <summary>Anahtar tanımlı değilse atlanır. Anahtar ortam değişkeninden okunur (süreç, yoksa kullanıcı düzeyi); depoya hiçbir yere yazılmaz.</summary>
public sealed class GeminiFactAttribute : FactAttribute
{
    public GeminiFactAttribute()
    {
        if (GeminiTestKey.Get() is null) Skip = "RAG_Gemini__ApiKey is not set.";
    }
}

public static class GeminiTestKey
{
    public const string Variable = "RAG_Gemini__ApiKey";

    public static string? Get()
    {
        var key = Environment.GetEnvironmentVariable(Variable) ?? Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.User);
        return string.IsNullOrWhiteSpace(key) ? null : key;
    }

    public static GeminiOptions Options() => new(Get()!, "gemini-3.1-flash-lite");
}

[Trait("Category", "Integration")]
public class GeminiSmokeTests
{
    [GeminiFact]
    public async Task Gemini_Chat_ReturnsNonEmpty_WhenKeyPresent()
    {
        using var chat = GeminiClients.CreateChatClient(GeminiTestKey.Options());

        ChatResponse? response = null;
        for (var attempt = 1; response is null; attempt++)       // the free tier's per-minute limit can reject a call made right after other tests
        {
            try { response = await chat.GetResponseAsync("Reply with the single word OK.", new ChatOptions { Temperature = 0f }); }
            catch (Exception) when (attempt < 3) { await Task.Delay(TimeSpan.FromSeconds(20)); }
        }

        Assert.False(string.IsNullOrWhiteSpace(response.Text));
    }

    [Fact]
    public void Options_RejectAMissingKey() =>
        Assert.Throws<ArgumentException>(() => GeminiClients.CreateChatClient(new GeminiOptions("  ", "gemini-3.1-flash-lite")));
}
