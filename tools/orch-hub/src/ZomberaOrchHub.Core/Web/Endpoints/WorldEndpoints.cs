using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;

namespace ZomberaOrchHub.Web.Endpoints;

public static class WorldEndpoints
{
    public static void Map(WebApplication app)
    {
        app.Lifetime.ApplicationStarted.Register(() =>
            app.Services.GetRequiredService<WorldScenePacker>().WarmUpInBackground());

        app.MapGet("/api/world/seeds", (HttpContext ctx, WorldViewerService svc) =>
        {
            var refresh = string.Equals(ctx.Request.Query["refresh"], "1", StringComparison.Ordinal)
                || string.Equals(ctx.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.GetCatalog(forceRefresh: refresh));
        });

        app.MapGet("/api/world/seeds/{id}/map", (string id, HttpContext ctx, WorldViewerService svc) =>
        {
            var variant = ctx.Request.Query["variant"].ToString();
            return ServeStatic(ctx, svc.ResolveSeedMap(id, variant), maxAgeSec: 30);
        });

        app.MapGet("/api/world/seeds/{id}/report", (string id, WorldViewerService svc) =>
        {
            var (code, body) = svc.ReadSeedReport(id);
            return Results.Json(body, statusCode: code);
        });

        // Inbuilt optimized 3D World Viewer + Prop Filler workbench
        app.MapGet("/world-viewer/app", (HttpContext ctx, WorldScenePacker packer) =>
            ServeStatic(ctx, packer.ResolveAppFile("index.html"), maxAgeSec: 30));

        app.MapGet("/world-viewer/app/{**path}", (string? path, HttpContext ctx, WorldScenePacker packer) =>
        {
            var maxAge = (path ?? "").StartsWith("vendor/", StringComparison.OrdinalIgnoreCase) ? 3600 : 30;
            return ServeStatic(ctx, packer.ResolveAppFile(path), maxAgeSec: maxAge);
        });

        // Fast binary & JSON world scene APIs (avoids 30+ MB JSON parse & 300+ uncached fetches in browser)
        app.MapGet("/api/world/viewer/{seedId}/manifest", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
        {
            var (code, body) = packer.GetManifest(seedId);
            ctx.Response.Headers.CacheControl = "private, max-age=15";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/world/viewer/{seedId}/overlays", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
        {
            var (code, body) = packer.GetOverlays(seedId);
            ctx.Response.Headers.CacheControl = "private, max-age=30";
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/world/viewer/{seedId}/terrain.bin", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
        {
            int.TryParse(ctx.Request.Query["step"], out var step);
            int normalized = step >= 4 ? 4 : (step <= 0 ? 2 : step);
            return ServeBytes(ctx, packer.GetBinaryLayer(seedId, "terrain", normalized));
        });

        app.MapGet("/api/world/viewer/{seedId}/roads.bin", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
        {
            var tier = ctx.Request.Query["tier"].ToString().Trim().ToLowerInvariant();
            var layer = tier switch { "major" => "roads-major", "local" => "roads-local", _ => "roads" };
            return ServeBytes(ctx, packer.GetBinaryLayer(seedId, layer));
        });

        app.MapGet("/api/world/viewer/{seedId}/roads-ribbons.bin", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
            ServeBytes(ctx, packer.GetBinaryLayer(seedId, "roads-ribbons")));

        app.MapGet("/api/world/viewer/{seedId}/terrain.png", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
            ServeStatic(ctx, packer.ResolveSeedTerrainPng(seedId), maxAgeSec: 300));

        app.MapGet("/api/world/viewer/{seedId}/dressing", (string seedId, HttpContext ctx, WorldScenePacker packer, GameSimService gameSim) =>
        {
            float.TryParse(ctx.Request.Query["cx"], out var cx);
            float.TryParse(ctx.Request.Query["cz"], out var cz);
            float.TryParse(ctx.Request.Query["r"], out var r);
            ctx.Response.Headers.CacheControl = "private, max-age=30";
            var (code, body) = packer.GetBaselineDressing(seedId, cx, cz, r, gameSim.GetConditionedScene(seedId));
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/world/edge-kit/index", (HttpContext ctx, WorldScenePacker packer) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=60";
            return Results.Json(packer.GetEdgeKitIndex());
        });

        app.MapGet("/api/world/viewer/{seedId}/buildings.bin", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
            ServeBytes(ctx, packer.GetBinaryLayer(seedId, "buildings")));

        app.MapGet("/api/world/viewer/{seedId}/lots.bin", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
            ServeBytes(ctx, packer.GetBinaryLayer(seedId, "lots")));

        app.MapGet("/api/world/building-kit/index", (HttpContext ctx, WorldScenePacker packer, BuildingLibraryService buildings) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=30";
            return Results.Json(packer.GetBuildingKitIndex(buildings));
        });

        app.MapGet("/api/world/building-kit/shells", (HttpContext ctx, WorldScenePacker packer) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=60";
            return Results.Json(packer.GetBuildingShellCatalog());
        });

        app.MapGet("/api/world/viewer/{seedId}/custom-props", (string seedId, HttpContext ctx, WorldScenePacker packer) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var (code, body) = packer.GetCustomProps(seedId);
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/world/viewer/{seedId}/custom-props", async (
            string seedId,
            HttpContext ctx,
            WorldScenePacker packer,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            SaveWorldPropsRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<SaveWorldPropsRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid custom props JSON" }, statusCode: 400); }

            var (code, body) = packer.SaveCustomProps(seedId, req?.Items, session.DisplayName);
            audit.Record(session.DisplayName, session.RemoteIp, "world-props-save", seedId, code, $"count={req?.Items?.Count ?? 0}");
            if (code == 200)
            {
                broadcaster.Publish("world-props-updated", new { seedId, count = req?.Items?.Count ?? 0, actor = session.DisplayName });
            }
            return Results.Json(body, statusCode: code);
        });

        // Legacy static 3D world viewer (viewer-current) kept available for side-by-side comparison
        app.MapGet("/world-viewer/current", (HttpContext ctx, WorldViewerService svc) =>
            ServeStatic(ctx, svc.ResolveViewerFile("current", "seed-1/index.html"), maxAgeSec: 15));

        app.MapGet("/world-viewer/current/{**path}", (string? path, HttpContext ctx, WorldViewerService svc) =>
        {
            var maxAge = IsLongCacheAsset(path) ? 300 : 15;
            return ServeStatic(ctx, svc.ResolveViewerFile("current", path), maxAgeSec: maxAge);
        });

        app.MapGet("/world-viewer/saved-city", (HttpContext ctx, WorldViewerService svc) =>
            ServeStatic(ctx, svc.ResolveViewerFile("saved-city", "index.html"), maxAgeSec: 60));

        app.MapGet("/world-viewer/saved-city/{**path}", (string? path, HttpContext ctx, WorldViewerService svc) =>
            ServeStatic(ctx, svc.ResolveViewerFile("saved-city", path), maxAgeSec: 300));
    }

    private static bool IsLongCacheAsset(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        return path.StartsWith("kit/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("edge-kit/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/vendor/", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);
    }

    private static IResult ServeBytes(HttpContext ctx, (int Code, byte[]? Bytes, string? ETag) res)
    {
        if (res.Code != 200 || res.Bytes is null)
            return Results.Json(new { ok = false, error = "world scene layer not found" }, statusCode: res.Code);
        if (!string.IsNullOrEmpty(res.ETag) && ctx.Request.Headers.IfNoneMatch.ToString() == res.ETag)
            return Results.StatusCode(304);
        if (!string.IsNullOrEmpty(res.ETag)) ctx.Response.Headers.ETag = res.ETag;
        ctx.Response.Headers.CacheControl = "private, max-age=300";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.Bytes(res.Bytes, "application/octet-stream");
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

    private sealed record SaveWorldPropsRequest(List<WorldCustomPropItem>? Items);
}
