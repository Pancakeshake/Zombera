using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;

namespace ZomberaOrchHub.Web.Endpoints;

public static class PrototypeEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/prototypes", (HttpContext ctx, PrototypeGeneratorService svc) =>
        {
            var area = ctx.Request.Query["area"].ToString();
            var limit = int.TryParse(ctx.Request.Query["limit"], out var n) ? n : 30;
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.List(area, limit));
        });

        app.MapGet("/api/prototypes/{id}", (string id, HttpContext ctx, PrototypeGeneratorService svc) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var (code, body) = svc.Get(id);
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/prototypes", async (
            HttpContext ctx,
            PrototypeGeneratorService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            CreatePrototypeRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<CreatePrototypeRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "Invalid prototype JSON payload." }, statusCode: 400); }

            var (code, body) = svc.StartAsync(req, session.DisplayName, broadcaster);
            audit.Record(session.DisplayName, session.RemoteIp, "prototype-start", req?.Kind ?? "", code, req?.Area ?? "all");
            return Results.Json(body, statusCode: code);
        });

        app.MapDelete("/api/prototypes/{id}", (
            string id,
            HttpContext ctx,
            PrototypeGeneratorService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            var (code, body) = svc.Delete(id);
            audit.Record(session.DisplayName, session.RemoteIp, "prototype-delete", id, code, "");
            if (code == 200) broadcaster.Publish("prototype-updated", new { action = "deleted", id, actor = session.DisplayName });
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/prototypes/{id}/input", (string id, HttpContext ctx, PrototypeGeneratorService svc) =>
            ServeStatic(ctx, svc.ResolveInputImage(id), maxAgeSec: 3600));

        app.MapGet("/api/prototypes/{id}/preview", (string id, HttpContext ctx, PrototypeGeneratorService svc) =>
            ServeStatic(ctx, svc.ResolveOutputFile(id, "index.html"), maxAgeSec: 15));

        app.MapGet("/api/prototypes/{id}/preview/{**path}", (string id, string? path, HttpContext ctx, PrototypeGeneratorService svc) =>
            ServeStatic(ctx, svc.ResolveOutputFile(id, path), maxAgeSec: 15));
    }

    private static IResult ServeStatic(HttpContext ctx, StaticFileResult res, int maxAgeSec)
    {
        if (!res.Ok || res.FilePath is null || res.Mime is null)
            return Results.Json(new { ok = false, error = res.Error ?? "not found" }, statusCode: res.StatusCode);
        if (!string.IsNullOrEmpty(res.ETag) && ctx.Request.Headers.IfNoneMatch.ToString() == res.ETag)
            return Results.StatusCode(304);
        if (!string.IsNullOrEmpty(res.ETag)) ctx.Response.Headers.ETag = res.ETag;
        ctx.Response.Headers.CacheControl = $"private, max-age={maxAgeSec}";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(res.FilePath, res.Mime);
    }
}
