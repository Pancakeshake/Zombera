namespace ZomberaOrchHub.Security;

public sealed class HubAuthMiddleware
{
    public const string IdentityItemKey = "HubSessionIdentity";
    private readonly RequestDelegate _next;

    public HubAuthMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext ctx, HubAuthService auth)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (IsPublicPath(path))
        {
            await _next(ctx);
            return;
        }

        var session = auth.AuthenticateRequest(ctx);
        if (session is null)
        {
            await RejectUnauthenticatedAsync(ctx, path);
            return;
        }

        ctx.Items[IdentityItemKey] = session;

        if (!auth.ValidateOrigin(ctx))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "forbidden origin" });
            return;
        }

        if (RequiresCsrfHeader(ctx.Request.Method, path) && !auth.ValidateCsrfToken(ctx, session))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "forbidden token" });
            return;
        }

        await _next(ctx);
    }

    public static HubSessionIdentity GetSession(HttpContext ctx) =>
        (HubSessionIdentity)(ctx.Items[IdentityItemKey] ?? throw new InvalidOperationException("Missing hub session."));

    private static bool IsPublicPath(string path) =>
        path.Equals("/login", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/auth/login", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/hub/icon.svg", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/hub/health", StringComparison.OrdinalIgnoreCase);

    private static bool RequiresCsrfHeader(string method, string path)
    {
        if (HttpMethods.IsPost(method) || HttpMethods.IsDelete(method))
        {
            return !path.Equals("/auth/logout", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private static async Task RejectUnauthenticatedAsync(HttpContext ctx, string path)
    {
        var isHtmlOrRoute = !Path.HasExtension(path) || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
        var isPage = isHtmlOrRoute && (
            path.Equals("/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/index.html", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/decisions", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/prop-catalog", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/asset-viewer", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/building-viewer", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/world-viewer", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/game-sim", StringComparison.OrdinalIgnoreCase));
        if (isPage && HttpMethods.IsGet(ctx.Request.Method))
        {
            ctx.Response.Redirect("/login");
            return;
        }
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await ctx.Response.WriteAsJsonAsync(new { ok = false, error = "authentication required", loginUrl = "/login" });
    }
}
