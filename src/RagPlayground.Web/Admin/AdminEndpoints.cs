using Microsoft.AspNetCore.Http.Features;
using RagPlayground.Infrastructure.Review;

namespace RagPlayground.Web.Admin;

public sealed record DecisionRequest(string? Decision);

public sealed class AdminLog;

public sealed record LoginRequest(string? Password);

public static class AdminEndpoints
{
    public const string CookieName = "rag_admin";
    public const string CsrfHeader = "X-Rag-Admin";

    public static void MapAdminEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin");

        // 1) Parola yapılandırılmamışsa yönetim kapalıdır (güvenli taraf).
        admin.AddEndpointFilter(async (context, next) =>
        {
            var auth = context.HttpContext.RequestServices.GetRequiredService<AdminAuth>();
            return auth.Enabled
                ? await next(context)
                : Results.Json(new { error = "Admin is disabled: the server did not receive RAG_Admin__Password. Set it and start the server from a new terminal." }, statusCode: 503);
        });

        // 2) Yazan her istek özel bir başlık ister: başka bir sitenin formu bu başlığı gönderemez (CSRF; çerez ayrıca SameSite=Strict).
        admin.AddEndpointFilter(async (context, next) =>
        {
            var method = context.HttpContext.Request.Method;
            var writes = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method);
            if (writes && context.HttpContext.Request.Headers[CsrfHeader] != "1")
                return Results.Json(new { error = $"Missing header {CsrfHeader}: 1." }, statusCode: 403);
            return await next(context);
        });

        admin.MapPost("/login", (LoginRequest? request, AdminAuth auth, HttpContext http) =>
        {
            var result = auth.SignIn(request?.Password ?? "");
            if (result.RateLimited) return Results.Json(new { error = "Too many wrong attempts. Wait a minute." }, statusCode: 429);
            if (result.Token is null) return Results.Json(new { error = "Wrong password." }, statusCode: 401);

            http.Response.Cookies.Append(CookieName, result.Token, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                MaxAge = TimeSpan.FromHours(2),
                IsEssential = true
            });
            return Results.NoContent();
        });

        // 3) Giriş yapılmış oturum gerektiren her şey bu grupta.
        var signedIn = admin.MapGroup("");
        signedIn.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var auth = http.RequestServices.GetRequiredService<AdminAuth>();
            return auth.IsValid(http.Request.Cookies[CookieName])
                ? await next(context)
                : Results.Json(new { error = "Sign in first." }, statusCode: 401);
        });

        signedIn.MapGet("/session", () => Results.NoContent());

        signedIn.MapGet("/reviews", async (IDocumentReviewService review, CancellationToken ct) =>
            Results.Ok(await review.ListPendingAsync(ct)));

        signedIn.MapPost("/documents", async (HttpRequest request, IDocumentReviewService review, IConfiguration config, ILogger<AdminLog> log, CancellationToken ct) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest(new { error = "Send the file as multipart form data (field name: file)." });

            // Aktarım katmanında da sınır: dosya sınırı + form üst bilgisi payı. Aşılırsa 413.
            var maxBytes = config.GetValue("Web:MaxUploadBytes", 10_485_760L);
            var limit = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = maxBytes + 1_048_576;

            IFormCollection form;
            try { form = await request.ReadFormAsync(ct); }
            catch (BadHttpRequestException ex) { return Results.Json(new { error = "The upload is too large or malformed." }, statusCode: ex.StatusCode); }
            catch (InvalidDataException) { return Results.BadRequest(new { error = "The upload is malformed." }); }

            var file = form.Files.GetFile("file");
            if (file is null) return Results.BadRequest(new { error = "No file was sent (field name: file)." });

            try
            {
                await using var stream = file.OpenReadStream();
                return Results.Ok(await review.SubmitAsync(stream, file.FileName, ct));
            }
            catch (UploadTooLargeException ex) { return Results.Json(new { error = ex.Message }, statusCode: 413); }
            catch (UploadRejectedException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Upload failed");
                return Results.Json(new { error = "The upload could not be processed." }, statusCode: 500);
            }
        });

        signedIn.MapPost("/reviews/{id:guid}/decision", async (Guid id, DecisionRequest? body, IDocumentReviewService review, ILogger<AdminLog> log, CancellationToken ct) =>
        {
            ReviewDecision? decision = body?.Decision switch
            {
                "confidential" => ReviewDecision.MarkConfidential,
                "asIs" => ReviewDecision.StoreAsIs,
                "reject" => ReviewDecision.Reject,
                _ => null
            };
            if (decision is null) return Results.BadRequest(new { error = "decision must be confidential, asIs or reject." });
            try { return Results.Ok(await review.DecideAsync(id, decision.Value, ct)); }
            catch (ReviewNotFoundException ex) { return Results.NotFound(new { error = ex.Message }); }
            catch (ReviewAlreadyDecidedException ex) { return Results.Conflict(new { error = ex.Message }); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Decision failed");
                return Results.Json(new { error = "The decision could not be processed." }, statusCode: 500);
            }
        });

        signedIn.MapPost("/logout", (AdminAuth auth, HttpContext http) =>
        {
            auth.Revoke(http.Request.Cookies[CookieName]);
            http.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
            return Results.NoContent();
        });
    }
}
