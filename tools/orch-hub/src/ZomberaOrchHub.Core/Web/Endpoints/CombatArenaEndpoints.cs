// CombatArenaEndpoints.cs — HTTP endpoints for the Orch Combat Arena (/combat-arena/*,
// modular combat GLB/weapon/trace assets, deterministic 30 Hz step API, and Kenshi batch matrix).

using Zombera.Combat.Melee.Actions;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Web.Endpoints;

public static class CombatArenaEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/combat-arena", (HttpContext ctx, CombatArenaService svc) =>
            ServeStatic(ctx, svc.ResolveAppFile("index.html"), maxAgeSec: 10));

        app.MapGet("/combat-arena/{**path}", (string? path, HttpContext ctx, CombatArenaService svc) =>
            ServeStatic(ctx, svc.ResolveAppFile(path), maxAgeSec: 10));

        app.MapGet("/api/combat-arena/assets/{**path}", (string? path, HttpContext ctx, CombatArenaService svc) =>
            ServeStatic(ctx, svc.ResolveAssetFile(path), maxAgeSec: 3600));

        app.MapGet("/api/combat-arena/catalog", (HttpContext ctx, CombatArenaService svc) =>
            ServeStatic(ctx, svc.ResolveCatalogFile(), maxAgeSec: 10));

        app.MapGet("/api/combat-arena/scenarios", (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { ok = true, scenarios = CombatArenaSim.BuiltInScenarioNames });
        });

        app.MapPost("/api/combat-arena/reset", async (HttpContext ctx, CombatArenaService svc, CancellationToken ct) =>
        {
            CombatArenaResetRequest? req = null;
            try { req = await ctx.Request.ReadFromJsonAsync<CombatArenaResetRequest>(ct); } catch { }
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.Reset(req));
        });

        app.MapPost("/api/combat-arena/step", async (HttpContext ctx, CombatArenaService svc, CancellationToken ct) =>
        {
            CombatArenaStepRequest? req = null;
            try { req = await ctx.Request.ReadFromJsonAsync<CombatArenaStepRequest>(ct); } catch { }
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.Step(req));
        });

        app.MapPost("/api/combat-arena/batch", async (HttpContext ctx, CombatArenaService svc, CancellationToken ct) =>
        {
            CombatArenaBatchRequest? req = null;
            try { req = await ctx.Request.ReadFromJsonAsync<CombatArenaBatchRequest>(ct); } catch { }
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.RunBatch(req));
        });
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
        return Results.File(res.FilePath, res.Mime, enableRangeProcessing: true);
    }
}
