using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;

namespace ZomberaOrchHub.Web.Endpoints;

public static class FlowNotesEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/flow-notes", (HttpContext ctx, FlowNotesService svc, PresenceAndLockService presence) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            var area = ctx.Request.Query["area"].ToString();
            var includeResolved = string.Equals(ctx.Request.Query["includeResolved"], "1", StringComparison.Ordinal)
                || string.Equals(ctx.Request.Query["includeResolved"], "true", StringComparison.OrdinalIgnoreCase);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(svc.List(area, includeResolved, session.DisplayName, presence.GetOnlineTeammates()));
        });

        app.MapPost("/api/flow-notes", async (
            HttpContext ctx,
            FlowNotesService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            CreateFlowNoteRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<CreateFlowNoteRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "Invalid note JSON." }, statusCode: 400); }

            var (code, body, created) = svc.Create(req, session.DisplayName);
            audit.Record(session.DisplayName, session.RemoteIp, "flow-note-create", created?.Id ?? "", code, created?.Area ?? "");
            if (code == 200 && created is not null)
            {
                broadcaster.Publish("flow-notes-updated", new { action = "create", id = created.Id, area = created.Area, actor = session.DisplayName });
                var target = string.IsNullOrEmpty(created.ForUser) ? "" : $" for {created.ForUser}";
                broadcaster.Publish("toast", new
                {
                    actor = session.DisplayName,
                    message = $"{session.DisplayName} added a {created.Kind} on {created.Area}{target}"
                });
            }
            return Results.Json(body, statusCode: code);
        });

        app.MapPost("/api/flow-notes/{id}/reply", async (
            string id,
            HttpContext ctx,
            FlowNotesService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            ReplyFlowNoteRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<ReplyFlowNoteRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "Invalid reply JSON." }, statusCode: 400); }

            var (code, body, note) = svc.AddReply(id, req, session.DisplayName);
            audit.Record(session.DisplayName, session.RemoteIp, "flow-note-reply", id, code, note?.Area ?? "");
            if (code == 200 && note is not null)
            {
                broadcaster.Publish("flow-notes-updated", new { action = "reply", id = note.Id, area = note.Area, actor = session.DisplayName });
                broadcaster.Publish("toast", new
                {
                    actor = session.DisplayName,
                    message = $"{session.DisplayName} replied on a {note.Area} note"
                });
            }
            return Results.Json(body, statusCode: code);
        });

        app.MapPatch("/api/flow-notes/{id}", async (
            string id,
            HttpContext ctx,
            FlowNotesService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            UpdateFlowNoteRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<UpdateFlowNoteRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "Invalid update JSON." }, statusCode: 400); }

            var (code, body, note) = svc.Update(id, req, session.DisplayName);
            audit.Record(session.DisplayName, session.RemoteIp, "flow-note-update", id, code, note?.Area ?? "");
            if (code == 200 && note is not null)
            {
                broadcaster.Publish("flow-notes-updated", new { action = "update", id = note.Id, area = note.Area, actor = session.DisplayName });
                if (req?.Resolved == true)
                {
                    broadcaster.Publish("toast", new { actor = session.DisplayName, message = $"{session.DisplayName} resolved a {note.Area} note" });
                }
            }
            return Results.Json(body, statusCode: code);
        });

        app.MapDelete("/api/flow-notes/{id}", (
            string id,
            HttpContext ctx,
            FlowNotesService svc,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            var (code, body) = svc.Delete(id);
            audit.Record(session.DisplayName, session.RemoteIp, "flow-note-delete", id, code, "");
            if (code == 200)
            {
                broadcaster.Publish("flow-notes-updated", new { action = "delete", id, actor = session.DisplayName });
            }
            return Results.Json(body, statusCode: code);
        });
    }
}
