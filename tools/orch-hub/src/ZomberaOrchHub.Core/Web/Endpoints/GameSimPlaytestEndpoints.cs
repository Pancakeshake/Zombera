// GameSimPlaytestEndpoints.cs — REST endpoints for live Unity YAML/JSON catalog browsing
// and interactive playtesting + batch probes across all 18 Zombera gameplay systems.

using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim.Playtest;

namespace ZomberaOrchHub.Web.Endpoints;

public static class GameSimPlaytestEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/game-sim/catalog", (HttpContext ctx, GameSimService svc) =>
        {
            var q = ctx.Request.Query["q"].ToString();
            var cat = ctx.Request.Query["category"].ToString();
            int.TryParse(ctx.Request.Query["limit"], out var limit);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.GetCatalogResponse(q, cat, limit));
        });

        app.MapPost("/api/game-sim/catalog/reload", (HttpContext ctx, GameSimService svc) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.ReloadCatalog());
        });

        app.MapGet("/api/game-sim/{seedId}/playtest/state", (string seedId, HttpContext ctx, GameSimService svc) =>
        {
            var (code, body) = svc.GetPlaytestState(seedId);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/game-sim/{seedId}/playtest/action", async (
            string seedId, HttpContext ctx, GameSimService svc, CancellationToken ct) =>
        {
            PlaytestActionRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<PlaytestActionRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid playtest action payload" }, statusCode: 400); }

            var (code, body) = svc.ExecutePlaytestAction(seedId, req);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/game-sim/{seedId}/playtest/probe", async (
            string seedId, HttpContext ctx, GameSimService svc, CancellationToken ct) =>
        {
            PlaytestProbeRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<PlaytestProbeRequest>(ct); }
            catch { req = new PlaytestProbeRequest(); }

            var (code, body) = svc.RunPlaytestProbe(seedId, req);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        GameSimUiArtEndpoints.Map(app);
    }
}
