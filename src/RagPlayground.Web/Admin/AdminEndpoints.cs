namespace RagPlayground.Web.Admin;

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
                : Results.Json(new { error = "Admin is disabled. Set the environment variable RAG_Admin__Password and restart." }, statusCode: 503);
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

        signedIn.MapPost("/logout", (AdminAuth auth, HttpContext http) =>
        {
            auth.Revoke(http.Request.Cookies[CookieName]);
            http.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
            return Results.NoContent();
        });
    }
}
