// GameSimEndpoints.cs — HTTP endpoints for the top-level Orch 'Game' tab:
// serves /game-sim/* static app, steps GameSimWorldHost on fixed ticks, syncs Unity tuning, and reports G1-G6 gates.

using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Web.Endpoints;

public static class GameSimEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/game-sim", (HttpContext ctx, GameSimService svc) =>
            ServeStatic(ctx, svc.ResolveAppFile("index.html"), maxAgeSec: 15));

        app.MapGet("/game-sim/{**path}", (string? path, HttpContext ctx, GameSimService svc) =>
            ServeStatic(ctx, svc.ResolveAppFile(path), maxAgeSec: 15));

        app.MapGet("/api/game-sim/assets/{file}", (string file, HttpContext ctx, GameSimService svc) =>
            ServeStatic(ctx, svc.ResolveGameSimAsset(file), maxAgeSec: 3600));

        app.MapGet("/api/game-sim/vehicles/{file}", (string file, HttpContext ctx, GameSimService svc) =>
            ServeStatic(ctx, svc.ResolveVehicleGlb(ResolveVehicleGlbAlias(file)), maxAgeSec: 3600));

        app.MapPost("/api/game-sim/{seedId}/step", async (
            string seedId, HttpContext ctx, GameSimService svc, CancellationToken ct) =>
        {
            GameSimStepRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<GameSimStepRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid game-sim step payload" }, statusCode: 400); }

            var (code, body) = svc.Step(seedId, req);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/game-sim/{seedId}/building/{buildingIdx:int}", (
            string seedId, int buildingIdx, HttpContext ctx, GameSimService svc) =>
        {
            float.TryParse(ctx.Request.Query["camX"], out var camX);
            float.TryParse(ctx.Request.Query["camZ"], out var camZ);
            var (code, body) = svc.GetBuildingDetail(seedId, buildingIdx, camX, camZ);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/game-sim/{seedId}/tuning", (string seedId, HttpContext ctx, GameSimService svc) =>
        {
            var (code, body) = svc.GetTuning(seedId);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/game-sim/{seedId}/tuning", async (
            string seedId, HttpContext ctx, GameSimService svc, CancellationToken ct) =>
        {
            GameSimTuning? req;
            try { req = await ctx.Request.ReadFromJsonAsync<GameSimTuning>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid tuning payload" }, statusCode: 400); }

            var (code, body) = svc.SetTuning(seedId, req);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/game-sim/gates", (HttpContext ctx, GameSimService svc) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.GetParityGates());
        });

        app.MapGet("/api/game-sim/{seedId}/stamp", (string seedId, HttpContext ctx, GameSimService svc) =>
        {
            var (code, body) = svc.GetSeedStamp(seedId);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/game-sim/{seedId}/reload", (string seedId, HttpContext ctx, GameSimService svc, WorldScenePacker packer) =>
        {
            var (code, body) = svc.ReloadSeed(seedId, packer);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/game-sim/{seedId}/road-audit", (string seedId, HttpContext ctx, GameSimService svc) =>
        {
            float? fx = float.TryParse(ctx.Request.Query["x"], out var x) ? x : null;
            float? fz = float.TryParse(ctx.Request.Query["z"], out var z) ? z : null;
            float.TryParse(ctx.Request.Query["r"], out var r);
            var (code, body) = svc.RunRoadAudit(seedId, fx, fz, r);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/game-sim/{seedId}/road-probe", (string seedId, HttpContext ctx, GameSimService svc) =>
        {
            float? fx = float.TryParse(ctx.Request.Query["x"], out var x) ? x : null;
            float? fz = float.TryParse(ctx.Request.Query["z"], out var z) ? z : null;
            float.TryParse(ctx.Request.Query["r"], out var r);
            int.TryParse(ctx.Request.Query["ticks"], out var ticks);
            var (code, body) = svc.RunRoadProbe(seedId, fx, fz, r, ticks);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/game-sim/{seedId}/road-mesh.bin", (string seedId, HttpContext ctx, GameSimService svc) =>
        {
            float? fx = float.TryParse(ctx.Request.Query["x"], out var x) ? x : null;
            float? fz = float.TryParse(ctx.Request.Query["z"], out var z) ? z : null;
            float.TryParse(ctx.Request.Query["r"], out var r);
            var (code, bytes, tris, junc, rds) = svc.BuildRoadMeshBinary(seedId, fx, fz, r);
            if (code != 200 || bytes is null) return Results.StatusCode(code);
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Road-Tris"] = tris.ToString();
            ctx.Response.Headers["X-Road-Junctions"] = junc.ToString();
            ctx.Response.Headers["X-Road-Polylines"] = rds.ToString();
            return Results.File(bytes, "application/octet-stream");
        });

        GameSimPlaytestEndpoints.Map(app);
    }

    private static readonly Dictionary<string, string> VehicleGlbAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["svp_sedan.glb"] = "svp_sedan1.glb",
        ["svp_pickup.glb"] = "svp_jeep4.glb",
        ["svp_van.glb"] = "svp_microbus1.glb",
        ["svp_car.glb"] = "svp_car1.glb",
        ["svp_jeep.glb"] = "svp_jeep1.glb",
        ["svp_suv.glb"] = "svp_jeep2.glb",
        ["svp_sportcar.glb"] = "svp_sportcar1.glb",
        ["svp_microbus.glb"] = "svp_microbus1.glb",
        ["svp_truck.glb"] = "svp_truck1.glb",
        ["svp_specialcar.glb"] = "svp_specialcar1.glb",
        ["mil_car.glb"] = "mil_car1.glb",
        ["mil_truck.glb"] = "mil_militarytruck1.glb",
        ["mil_tank.glb"] = "mil_tank1.glb"
    };

    public static string ResolveVehicleGlbAlias(string? file)
    {
        var clean = (file ?? "").Trim();
        return VehicleGlbAliases.TryGetValue(clean, out var mapped) ? mapped : clean;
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
