// WorldSimEndpoints.cs — HTTP endpoints for stepping Zombera's real Traffic/Crowd/Population
// simulation in the World 3D Viewer and streaming real vehicle LOD2 assets.

using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Web.Endpoints;

public static class WorldSimEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/world/sim/{seedId}/step", async (
            string seedId,
            HttpContext ctx,
            WorldSimService sim,
            CancellationToken ct) =>
        {
            WorldSimStepRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<WorldSimStepRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid sim step payload" }, statusCode: 400); }

            var (code, body) = sim.Step(seedId, req);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/world/sim/{seedId}/building/{buildingIdx:int}", (
            string seedId,
            int buildingIdx,
            HttpContext ctx,
            WorldSimService sim) =>
        {
            float.TryParse(ctx.Request.Query["camX"], out var camX);
            float.TryParse(ctx.Request.Query["camZ"], out var camZ);
            var (code, body) = sim.GetBuildingDetail(seedId, buildingIdx, camX, camZ);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/world/sim/vehicle/{kind}/fbx", (
            string kind,
            HttpContext ctx,
            WorldSimService sim) => ServeStatic(ctx, sim.ResolveVehicleAsset(kind, "fbx"), maxAgeSec: 3600));

        app.MapGet("/api/world/sim/vehicle/{kind}/texture", (
            string kind,
            HttpContext ctx,
            WorldSimService sim) => ServeStatic(ctx, sim.ResolveVehicleAsset(kind, "texture"), maxAgeSec: 3600));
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
