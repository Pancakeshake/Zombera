using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Web.Endpoints;

public static class PropCatalogEndpoints
{
    public static void Map(WebApplication app)
    {
        // Pre-warm the 2,450+ prop catalog asynchronously after startup so the tab opens instantly.
        app.Lifetime.ApplicationStarted.Register(() =>
            app.Services.GetRequiredService<PropCatalogService>().WarmUpInBackground());

        app.MapGet("/prop-catalog", (HttpContext ctx, PropCatalogService svc) =>
            ServeStatic(ctx, svc.ResolveStaticViewerFile("index.html"), maxAgeSec: 60));

        app.MapGet("/prop-catalog/{**path}", (string? path, HttpContext ctx, PropCatalogService svc) =>
            ServeStatic(ctx, svc.ResolveStaticViewerFile(path), maxAgeSec: 300));

        app.MapGet("/api/props/viewer-index", (HttpContext ctx, PropCatalogService svc) =>
        {
            var refresh = string.Equals(ctx.Request.Query["refresh"], "1", StringComparison.Ordinal)
                || string.Equals(ctx.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
            ctx.Response.Headers.CacheControl = refresh ? "no-store" : "private, max-age=60";
            return Results.Json(svc.GetViewerIndex(forceRefresh: refresh));
        });

        app.MapGet("/api/props/catalog", (HttpContext ctx, PropCatalogService svc) =>
        {
            var q = ctx.Request.Query;
            int.TryParse(q["page"], out var page);
            int.TryParse(q["pageSize"], out var pageSize);
            var refresh = string.Equals(q["refresh"], "1", StringComparison.Ordinal)
                || string.Equals(q["refresh"], "true", StringComparison.OrdinalIgnoreCase);
            var args = new PropQueryArgs(
                Query: q["q"].ToString(),
                Category: q["category"].ToString(),
                Rule1000: q["rule1000"].ToString(),
                Lod: q["lod"].ToString(),
                Shared: q["shared"].ToString(),
                Stage: q["stage"].ToString(),
                Slot: q["slot"].ToString(),
                Sort: q["sort"].ToString(),
                Page: page <= 0 ? 1 : page,
                PageSize: pageSize <= 0 ? 48 : pageSize,
                ForceRefresh: refresh);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.QueryProps(args));
        });

        app.MapGet("/api/props/item/{id}", (string id, PropCatalogService svc) =>
        {
            var (code, body) = svc.GetPropDetail(id);
            return Results.Json(body, statusCode: code);
        });

        app.MapGet("/api/props/item/{id}/preview", (string id, HttpContext ctx, PropCatalogService svc, ImageThumbnailService thumbs) =>
        {
            int.TryParse(ctx.Request.Query["w"], out var maxW);
            var res = thumbs.ResolveThumbnail(svc.ResolvePropPreview(id), maxW);
            return ServeStatic(ctx, res, maxAgeSec: maxW > 0 ? 86400 : 3600);
        });

        app.MapGet("/api/props/item/{id}/fbx", (string id, HttpContext ctx, PropCatalogService svc) =>
            ServeStatic(ctx, svc.ResolvePropFbx(id), maxAgeSec: 600));

        app.MapGet("/api/props/item/{id}/texture/{file}", (string id, string file, HttpContext ctx, PropCatalogService svc, ImageThumbnailService thumbs) =>
        {
            int.TryParse(ctx.Request.Query["w"], out var maxW);
            var res = thumbs.ResolveThumbnail(svc.ResolvePropTexture(id, file), maxW);
            return ServeStatic(ctx, res, maxAgeSec: maxW > 0 ? 86400 : 3600);
        });

        app.MapGet("/api/props/shared-materials", (HttpContext ctx, PropCatalogService svc) =>
        {
            var refresh = string.Equals(ctx.Request.Query["refresh"], "1", StringComparison.Ordinal)
                || string.Equals(ctx.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
            ctx.Response.Headers.CacheControl = refresh ? "no-store" : "private, max-age=60";
            return Results.Json(svc.GetSharedMaterialLibrary(forceRefresh: refresh));
        });

        app.MapGet("/api/props/shared-materials/tex/{group}/{slot}/{kind}", (string group, string slot, string kind, HttpContext ctx, PropCatalogService svc, ImageThumbnailService thumbs) =>
        {
            int.TryParse(ctx.Request.Query["w"], out var maxW);
            var res = thumbs.ResolveThumbnail(svc.ResolveSharedMaterialTexture(group, slot, kind), maxW);
            return ServeStatic(ctx, res, maxAgeSec: maxW > 0 ? 86400 : 3600);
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
        return Results.File(res.FilePath, res.Mime);
    }
}
