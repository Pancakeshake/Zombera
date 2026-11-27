using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;

namespace ZomberaOrchHub.Web.Endpoints;

public static class AntigravityChatEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/orch-dev/chat", (HttpContext ctx, AntigravityChatBridgeService svc) =>
        {
            var limit = int.TryParse(ctx.Request.Query["limit"], out var n) ? n : 24;
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.GetState(limit));
        });

        app.MapPost("/api/orch-dev/chat/send", async (
            HttpContext ctx,
            AntigravityChatBridgeService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            OrchDevSendRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<OrchDevSendRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "Invalid send payload." }, statusCode: 400); }

            var (code, body) = svc.SendAsync(req?.Text, session.DisplayName, broadcaster);
            audit.Record(session.DisplayName, session.RemoteIp, "orch-dev-send", "orch-dev", code, code == 202 ? "queued" : "rejected");
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/orch-dev/chat/config", async (
            HttpContext ctx,
            AntigravityChatBridgeService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            OrchDevConfigRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<OrchDevConfigRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "Invalid config payload." }, statusCode: 400); }

            var (code, body) = svc.UpdateConfig(req);
            audit.Record(session.DisplayName, session.RemoteIp, "orch-dev-config", req?.ConversationId ?? "", code, code == 200 ? "ok" : "error");
            if (code == 200)
            {
                broadcaster.Publish("orch-dev-updated", new { action = "config", conversationId = req?.ConversationId ?? "", actor = session.DisplayName });
                broadcaster.Publish("toast", new { actor = session.DisplayName, message = $"{session.DisplayName} updated Orchestrator Dev Antigravity route" });
            }
            return Results.Json(body, statusCode: code);
        });
    }
}
