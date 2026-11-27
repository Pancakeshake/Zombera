using System.Text.Json.Nodes;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;
using ZomberaOrchHub.Workers;

namespace ZomberaOrchHub.Web.Endpoints;

public static class PromptContextEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/prompt-context/catalog", (HttpContext ctx, PresenceAndLockService presence) =>
        {
            presence.TouchActivity();
            var svc = ctx.RequestServices.GetService<PromptContextService>();
            if (svc is null) return Results.Json(new { ok = false, error = "prompt context unavailable" }, statusCode: 503);
            return Results.Json(svc.GetCatalog());
        });

        app.MapGet("/api/prompt-context/recent-images", (HttpContext ctx, PresenceAndLockService presence) =>
        {
            presence.TouchActivity();
            var svc = ctx.RequestServices.GetService<PromptContextService>();
            if (svc is null) return Results.Json(new { ok = false, error = "prompt context unavailable" }, statusCode: 503);
            var lim = int.TryParse(ctx.Request.Query["limit"], out var n) ? n : 20;
            return Results.Json(new { ok = true, images = svc.GetRecentImages(lim) });
        });

        app.MapGet("/api/prompt-context/recent-image", (HttpContext ctx) =>
        {
            var svc = ctx.RequestServices.GetService<PromptContextService>();
            var key = ctx.Request.Query["key"].ToString();
            if (svc is null) return Results.NotFound();
            var (ok, bytes, mime) = svc.ReadRecentArtifactImage(key);
            if (!ok || bytes is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=120";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.Bytes(bytes, mime);
        });

        app.MapPost("/api/prompt-context/build", async (
            HttpContext ctx,
            PresenceAndLockService presence,
            CancellationToken ct) =>
        {
            presence.TouchActivity();
            var svc = ctx.RequestServices.GetService<PromptContextService>();
            if (svc is null) return Results.Json(new { ok = false, error = "prompt context unavailable" }, statusCode: 503);
            PromptContextRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<PromptContextRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid prompt context request" }, statusCode: 400); }
            return Results.Json(svc.BuildContext(req));
        });

        app.MapPost("/api/prompt-context/send", async (
            HttpContext ctx,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            PresenceAndLockService presence,
            CancellationToken ct) =>
        {
            presence.TouchActivity();
            var session = HubAuthMiddleware.GetSession(ctx);
            PromptSendRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<PromptSendRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid send request" }, statusCode: 400); }

            var prompt = (req?.Prompt ?? "").Trim();
            var targetId = (req?.TargetId ?? "").Trim();
            if (string.IsNullOrWhiteSpace(prompt))
                return Results.Json(new { ok = false, error = "Prompt cannot be empty." }, statusCode: 400);

            var svc = ctx.RequestServices.GetService<PromptContextService>();
            var target = svc?.BuildTargets().FirstOrDefault(t => t.Id.Equals(targetId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
                return Results.Json(new { ok = false, error = $"Unknown AI target '{targetId}'." }, statusCode: 400);

            if (target.Kind == "antigravity")
            {
                var agy = ctx.RequestServices.GetService<AntigravityChatBridgeService>();
                if (agy is null) return Results.Json(new { ok = false, error = "Antigravity bridge unavailable." }, statusCode: 503);
                var (code, body) = agy.SendAsync(prompt, session.DisplayName, broadcaster, target.Destination);
                audit.Record(session.DisplayName, session.RemoteIp, "prompt-send", target.Id, code, code == 202 ? "queued" : "rejected");
                return Results.Json(body, statusCode: code);
            }

            if (target.Kind == "thread")
            {
                var bridge = ctx.RequestServices.GetService<IOrchActionBridge>();
                if (bridge is null) return Results.Json(new { ok = false, error = "Orch thread bridge unavailable." }, statusCode: 503);
                var payload = new JsonObject
                {
                    ["action"] = "chat-send",
                    ["target"] = target.Destination,
                    ["text"] = prompt
                };
                var res = await bridge.InvokeActionAsync("chat-send", payload, session.DisplayName, ct);
                audit.Record(session.DisplayName, session.RemoteIp, "prompt-send", target.Id, res.StatusCode, res.Ok ? "sent" : "failed");
                if (res.Ok) broadcaster.Publish("toast", new { actor = session.DisplayName, message = $"{session.DisplayName} sent AI context prompt to {target.Label}" });
                return Results.Json(res.Body, statusCode: res.StatusCode);
            }

            return Results.Json(new { ok = true, clipboardOnly = true, message = "Copy prompt to clipboard for manual paste." });
        });
    }
}
