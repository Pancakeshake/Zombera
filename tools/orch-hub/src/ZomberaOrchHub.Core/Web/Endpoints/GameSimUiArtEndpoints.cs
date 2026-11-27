// GameSimUiArtEndpoints.cs — Read-only HTTP endpoints serving Zombera's real Unity UI
// sprite-sheet manifest (parsed from .meta files) and allowlisted PNG/TTF UI art assets.

using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Web.Endpoints;

public static class GameSimUiArtEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/game-sim/unity-art/manifest", (HttpContext ctx, GameSimService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=30";
            return Results.Json(new { ok = true, manifest = svc.GetUiArtManifest() });
        });

        app.MapGet("/api/game-sim/unity-art/file/{**relPath}", (string? relPath, HttpContext ctx, GameSimService svc) =>
        {
            var res = svc.ResolveUiArtFile(relPath);
            if (!res.Ok || res.FilePath is null || res.Mime is null)
                return Results.Json(new { ok = false, error = res.Error ?? "art asset not found" }, statusCode: res.StatusCode);

            if (!string.IsNullOrEmpty(res.ETag) && ctx.Request.Headers.IfNoneMatch.ToString() == res.ETag)
                return Results.StatusCode(304);
            if (!string.IsNullOrEmpty(res.ETag)) ctx.Response.Headers.ETag = res.ETag;
            ctx.Response.Headers.CacheControl = "private, max-age=3600";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(res.FilePath, res.Mime, enableRangeProcessing: true);
        });

        app.MapGet("/api/game-sim/enviro-microsplat/manifest", (HttpContext ctx, GameSimService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=30";
            return Results.Json(new { ok = true, manifest = svc.GetEnvironmentManifest() });
        });

        app.MapGet("/api/game-sim/enviro-microsplat/tex/{**relPath}", (
            string? relPath, HttpContext ctx, GameSimService svc) =>
        {
            var res = svc.ResolveEnvironmentAssetFile(relPath);
            if (!res.Ok || res.FilePath is null || res.Mime is null)
                return Results.Json(new { ok = false, error = res.Error ?? "environment texture not found" }, statusCode: res.StatusCode);

            var thumbs = ctx.RequestServices.GetService<ImageThumbnailService>();
            if (thumbs != null && int.TryParse(ctx.Request.Query["size"], out var sizePx) && sizePx > 0)
                res = thumbs.ResolveTextureTile(res, sizePx);

            if (!res.Ok || res.FilePath is null || res.Mime is null)
                return Results.Json(new { ok = false, error = "texture resize failed" }, statusCode: 500);

            if (!string.IsNullOrEmpty(res.ETag) && ctx.Request.Headers.IfNoneMatch.ToString() == res.ETag)
                return Results.StatusCode(304);
            if (!string.IsNullOrEmpty(res.ETag)) ctx.Response.Headers.ETag = res.ETag;
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(res.FilePath, res.Mime, enableRangeProcessing: true);
        });

        app.MapGet("/api/game-sim/audio/manifest", (HttpContext ctx, GameSimService svc) =>
        {
            ctx.Response.Headers.CacheControl = "private, max-age=60";
            return Results.Json(new { ok = true, manifest = svc.GetAudioManifest() });
        });

        app.MapGet("/api/game-sim/audio/file/{**relPath}", (string? relPath, HttpContext ctx, GameSimService svc) =>
        {
            var res = svc.ResolveAudioFile(relPath);
            if (!res.Ok || res.FilePath is null || res.Mime is null)
                return Results.Json(new { ok = false, error = res.Error ?? "audio clip not found" }, statusCode: res.StatusCode);

            if (!string.IsNullOrEmpty(res.ETag) && ctx.Request.Headers.IfNoneMatch.ToString() == res.ETag)
                return Results.StatusCode(304);
            if (!string.IsNullOrEmpty(res.ETag)) ctx.Response.Headers.ETag = res.ETag;
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(res.FilePath, res.Mime, enableRangeProcessing: true);
        });
    }
}
