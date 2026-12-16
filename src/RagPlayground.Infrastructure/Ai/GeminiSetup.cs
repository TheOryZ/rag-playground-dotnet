using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.AI;

namespace RagPlayground.Infrastructure.Ai;

/// <summary>Google Gemini ayarları. <paramref name="ApiKey"/> yapılandırmaya yalnızca ortam değişkeniyle gelir (RAG_Gemini__ApiKey), depoya yazılmaz.</summary>
public sealed record GeminiOptions(string ApiKey, string Model = "gemini-3.1-flash-lite");

/// <summary>Gemini'yi MEAI <see cref="IChatClient"/> olarak sunar (resmi Google.GenAI paketi); uygulamanın geri kalanı Gemini'yi görmez (ADR-0001).</summary>
public static class GeminiClients
{
    public static IChatClient CreateChatClient(GeminiOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ApiKey)) throw new ArgumentException("The Gemini API key is empty.", nameof(options));
        var client = new Client(apiKey: options.ApiKey, httpOptions: new HttpOptions { Timeout = 120_000 });
        return client.AsIChatClient(options.Model);
    }
}
