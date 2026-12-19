using Microsoft.AspNetCore.RateLimiting;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Routing;
using RagPlayground.Infrastructure;
using RagPlayground.Web;
using RagPlayground.Web.Admin;

// Yalnızca localhost (ADR-0011). Ortam değişkenleri appsettings.json'ı ezer: RAG_Database__ConnectionString, RAG_Gemini__ApiKey, RAG_Admin__Password.
var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddEnvironmentVariables(prefix: "RAG_");
builder.WebHost.UseUrls(WebSettings.ResolveUrls(builder.Configuration).ToArray());
builder.Services.AddRagPlayground(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
// OWASP LLM06: her soru bir model çağrısı. Tek kullanıcılı localhost için cömert, ama kaçak bir döngüyü durdurur.
// Ayar, uygulama kurulurken değil seçenekler çözülürken okunur (test ve ortam yapılandırması da geçerli olsun).
builder.Services.AddOptions<RateLimiterOptions>().Configure<IConfiguration>((o, config) =>
{
    var askPerMinute = config.GetValue("Web:AskPerMinute", 20);
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddFixedWindowLimiter("ask", w => { w.PermitLimit = askPerMinute; w.Window = TimeSpan.FromMinutes(1); w.QueueLimit = 0; });
    o.OnRejected = (context, _) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        return ValueTask.CompletedTask;
    };
});
builder.Services.AddRateLimiter(_ => { });
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddSingleton<RagPlayground.Infrastructure.Review.IDocumentReviewService>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var root = Path.GetFullPath(config["Web:UploadsRoot"] ?? "uploads", sp.GetRequiredService<IHostEnvironment>().ContentRootPath);
    return new RagPlayground.Infrastructure.Review.DocumentReviewService(
        root, config.GetValue("Web:MaxUploadBytes", 10_485_760L),
        sp.GetRequiredService<RagPlayground.Core.Ingestion.IngestionService>(),
        [new RagPlayground.Infrastructure.Documents.DocxExtractor(), new RagPlayground.Infrastructure.Documents.PdfExtractor()]);
});
builder.Services.AddSingleton(sp => new AdminAuth(sp.GetRequiredService<IConfiguration>()["Admin:Password"], sp.GetRequiredService<TimeProvider>()));

var app = builder.Build();

// DNS rebinding ve yanlışlıkla ağa açılmaya karşı: Host başlığı loopback değilse 400.
app.Use(async (context, next) =>
{
    if (!WebSettings.IsLoopbackHost(context.Request.Host))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("Bad host.");
        return;
    }
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

app.MapAdminEndpoints();

const int MaxQuestionLength = 2000;

app.MapPost("/api/ask", async (AskRequest? request, IQuestionService questions, ILogger<Program> log, CancellationToken ct) =>
{
    if (request is null || string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > MaxQuestionLength)
        return Results.BadRequest(new { error = $"Send a question of 1 to {MaxQuestionLength} characters." });
    try
    {
        var answer = await questions.AskAsync(request.Question, ct);
        return Results.Ok(AskResponse.From(answer));
    }
    catch (OperationCanceledException) { throw; }
    catch (Exception ex)
    {
        // Ayrıntı yalnızca günlüğe: yanıt bağlantı bilgisi gibi şeyleri sızdırmamalı.
        log.LogError(ex, "Answering failed");
        return Results.Json(new { error = "Something went wrong while answering. Check that the database and Ollama are running." }, statusCode: 500);
    }
}).RequireRateLimiting("ask");

app.Run();

public sealed record AskRequest(string? Question);

public sealed record AskResponse(string Answer, bool Grounded, IReadOnlyList<string> Sources, string? Route, IReadOnlyList<string> ToolLines)
{
    public static AskResponse From(Answer answer) => new(
        answer.Text, answer.Grounded, answer.Sources,
        answer.Route is { } r ? $"{(r.Target == ModelTarget.Hosted ? "hosted" : "local")}: {r.ReasonCode}" : null,
        answer.ToolLines ?? []);
}

public partial class Program;
