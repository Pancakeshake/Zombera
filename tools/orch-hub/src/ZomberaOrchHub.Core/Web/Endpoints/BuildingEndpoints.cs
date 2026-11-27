using System.Text.Json;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;

namespace ZomberaOrchHub.Web.Endpoints;

public static class BuildingEndpoints
{
    public static void Map(WebApplication app)
    {
        // Static workbenches: /asset-viewer/* and /building-viewer/*
        app.MapGet("/asset-viewer", (HttpContext ctx, BuildingLibraryService svc) =>
            ServeStatic(ctx, svc.ResolveStaticViewerFile("asset-viewer", "index.html"), maxAgeSec: 60));
        app.MapGet("/asset-viewer/{**path}", (string? path, HttpContext ctx, BuildingLibraryService svc) =>
        {
            var maxAge = string.Equals(path, "viewport-engine.js", StringComparison.OrdinalIgnoreCase) ? 86400 : 300;
            return ServeStatic(ctx, svc.ResolveStaticViewerFile("asset-viewer", path), maxAgeSec: maxAge);
        });

        app.MapGet("/building-viewer", (HttpContext ctx, BuildingLibraryService svc) =>
            ServeStatic(ctx, svc.ResolveStaticViewerFile("building-viewer", "index.html"), maxAgeSec: 60));
        app.MapGet("/building-viewer/{**path}", (string? path, HttpContext ctx, BuildingLibraryService svc) =>
            ServeStatic(ctx, svc.ResolveStaticViewerFile("building-viewer", path), maxAgeSec: 60));

        // Building library & realtime layout API
        app.MapGet("/api/buildings", (BuildingLibraryService svc) =>
            Results.Json(svc.GetCatalog()));

        app.MapGet("/api/buildings/kit-materials.mtl", (HttpContext ctx, BuildingLibraryService svc) =>
            ServeStatic(ctx, svc.ResolveMtlFile(), maxAgeSec: 300));

        app.MapGet("/api/buildings/{id}/layout", (string id, BuildingLibraryService svc) =>
        {
            var (code, body) = svc.ReadLayout(id);
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/buildings/{id}/obj", (string id, HttpContext ctx, BuildingLibraryService svc) =>
            ServeStatic(ctx, svc.ResolveObjFile(id), maxAgeSec: 300));

        app.MapGet("/api/buildings/uma-civilian/{variant}", (string variant, HttpContext ctx, BuildingLibraryService svc) =>
            ServeStatic(ctx, svc.ResolveUmaCivilianGlb(variant), maxAgeSec: 86400));

        app.MapPost("/api/buildings/custom", async (
            HttpContext ctx,
            BuildingLibraryService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            SaveCustomBody? req;
            try { req = await ctx.Request.ReadFromJsonAsync<SaveCustomBody>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid custom layout JSON" }, statusCode: 400); }

            if (req is null) return Results.Json(new { ok = false, error = "missing body" }, statusCode: 400);
            var (code, body) = svc.SaveCustomLayout(req.Id, req.Name, req.Layout, session.DisplayName);
            audit.Record(session.DisplayName, session.RemoteIp, "building-save", req.Id ?? "", code, code == 200 ? "saved" : "error");
            if (code == 200)
            {
                broadcaster.Publish("buildings-updated", new { id = req.Id, actor = session.DisplayName });
                broadcaster.Publish("toast", new { actor = session.DisplayName, message = $"{session.DisplayName} saved building layout {req.Name ?? req.Id}" });
            }
            return Results.Json(body, statusCode: code);
        });

        app.MapDelete("/api/buildings/custom/{id}", (
            string id,
            HttpContext ctx,
            BuildingLibraryService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            var (code, body) = svc.DeleteCustomLayout(id);
            audit.Record(session.DisplayName, session.RemoteIp, "building-delete", id, code, code == 200 ? "deleted" : "error");
            if (code == 200) broadcaster.Publish("buildings-updated", new { id, deleted = true, actor = session.DisplayName });
            return Results.Json(body, statusCode: code);
        });
    }

    private static IResult ServeStatic(HttpContext ctx, StaticFileResult res, int maxAgeSec)
    {
        if (!res.Ok || res.FilePath is null || res.Mime is null)
        {
            return Results.Json(new { ok = false, error = res.Error ?? "not found" }, statusCode: res.StatusCode);
        }
        if (!string.IsNullOrEmpty(res.ETag) && ctx.Request.Headers.IfNoneMatch.ToString() == res.ETag)
        {
            return Results.StatusCode(304);
        }
        if (!string.IsNullOrEmpty(res.ETag)) ctx.Response.Headers.ETag = res.ETag;
        ctx.Response.Headers.CacheControl = $"private, max-age={maxAgeSec}";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(res.FilePath, res.Mime);
    }

    private sealed record SaveCustomBody(string? Id, string? Name, JsonElement Layout);
}
