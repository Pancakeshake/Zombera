using System.Text.Json;
using System.Text.Json.Nodes;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Storage;
using ZomberaOrchHub.Workers;

namespace ZomberaOrchHub.Web.Endpoints;

public static class OrchApiEndpoints
{
    private static readonly HashSet<string> AllowedActions = new(StringComparer.Ordinal)
    {
        "pause", "resume", "dispatch", "dispatch-suggest", "dispatch-send", "retry", "refresh",
        "queue-cancel", "queue-clear-old",
        "decide-answer", "chat-send", "chat-handoff", "chat-pause", "chat-resume",
        "chat-ask-answer", "chat-ask-close", "control-run-city-layout", "control-queue-world",
        "control-send-seed-digest", "control-run-sim", "control-send-digest"
    };

    private static readonly HashSet<string> DecisionActions = new(StringComparer.Ordinal)
    {
        "decide-answer", "chat-ask-answer", "chat-ask-close"
    };

    public static void Map(WebApplication app)
    {
        MapPageAndMedia(app);
        MapReadApis(app);
        MapWriteApis(app);
    }

    private static void MapPageAndMedia(WebApplication app)
    {
        app.MapGet("/", ServeIndexAsync);
        app.MapGet("/index.html", ServeIndexAsync);

        app.MapGet("/media/{id}", (string id, HttpContext ctx, OrchMediaService media) =>
        {
            var res = media.ReadChatMedia(id);
            if (!res.Ok || res.Bytes is null) return Results.Json(new { ok = false, error = res.Error }, statusCode: res.StatusCode);
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.Bytes(res.Bytes, res.Mime!);
        });

        app.MapGet("/api/control-media", (HttpContext ctx, OrchMediaService media) =>
        {
            var res = media.ReadControlMedia(ctx.Request.Query["kind"], ctx.Request.Query["id"]);
            if (!res.Ok || res.Bytes is null) return Results.Json(new { ok = false, error = res.Error }, statusCode: res.StatusCode);
            ctx.Response.Headers.CacheControl = "private, max-age=300";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.Bytes(res.Bytes, res.Mime!);
        });

        app.MapGet("/api/control-layout", (HttpContext ctx, OrchMediaService media) =>
        {
            var (code, body) = media.ReadControlBuildingLayout(ctx.Request.Query["id"]);
            return Results.Json(body, statusCode: code);
        });
    }

    private static void MapReadApis(WebApplication app)
    {
        app.MapGet("/api/live", (HttpContext ctx, OrchFileCacheService cache, PresenceAndLockService presence) =>
        {
            presence.TouchActivity();
            var since = int.TryParse(ctx.Request.Query["since"], out var n) ? n : -1;
            return Results.Json(cache.BuildLiveDelta(since));
        });

        app.MapGet("/api/state", (HttpContext ctx, OrchFileCacheService cache, PresenceAndLockService presence) =>
        {
            presence.TouchActivity();
            return ServeCachedJson(ctx, cache.ReadServeStateWithLiveHolds(), "{\"ok\":true,\"holds\":[],\"inbox\":[]}");
        });

        app.MapGet("/api/highlights", (HttpContext ctx, OrchFileCacheService cache) =>
            ServeCachedJson(ctx, cache.ReadUsageFile("highlights.json"), "{\"ok\":true,\"highlights\":[]}"));

        app.MapGet("/api/cli-history", (HttpContext ctx, OrchFileCacheService cache) =>
            ServeCachedJson(ctx, cache.ReadUsageFile("cli-history-cache.json"), "{\"ok\":true,\"items\":[]}"));

        app.MapGet("/api/decisions", (OrchThreadReaderService threads) =>
        {
            var open = threads.ReadOpenDecisions();
            return Results.Json(new { ok = true, decisions = open ?? JsonDocument.Parse("[]").RootElement });
        });

        app.MapGet("/decisions", async (HttpContext ctx, IOrchActionBridge bridge, HubOptions options, CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            var res = await bridge.InvokeQueryAsync("decisions-html", new { token = session.CsrfToken, port = options.Config.Port }, ct);
            if (res.Ok && res.Body.TryGetProperty("html", out var hProp))
            {
                return Results.Content(hProp.GetString() ?? "", "text/html; charset=utf-8");
            }
            return Results.Json(res.Body, statusCode: res.StatusCode);
        });

        app.MapGet("/api/playground-cycles", (HttpContext ctx, PresenceAndLockService presence) =>
        {
            presence.TouchActivity();
            var cycles = ctx.RequestServices.GetService<DevCycleMetricsService>();
            if (cycles is null) return Results.Json(new { ok = false, error = "cycle metrics unavailable" }, statusCode: 503);
            var force = string.Equals(ctx.Request.Query["refresh"], "1", StringComparison.Ordinal);
            return Results.Json(cycles.GetSnapshot(force));
        });

        app.MapGet("/api/playground-live", (
            ClaudeSessionReaderService claude,
            RemoteAgentRegistryService remoteAgents,
            PresenceAndLockService presence) =>
        {
            presence.TouchActivity();
            var localSessions = claude.GetLiveSessions(8, 45, 3);
            var localTrees = claude.GetSessionTrees(12, 5);
            var localActive = localTrees.Count(t => t.Running || t.Children.Any(c => c.Running));
            return Results.Json(new
            {
                ok = true,
                utc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                hostOwner = remoteAgents.HostOwner,
                hostMachine = remoteAgents.HostMachine,
                peers = remoteAgents.GetPeers(localTrees.Count, localActive),
                sessions = remoteAgents.BuildMergedSessions(localSessions),
                trees = remoteAgents.BuildMergedTrees(localTrees)
            });
        });

        app.MapGet("/api/thread", async (HttpContext ctx, OrchThreadReaderService threads, IOrchActionBridge bridge, CancellationToken ct) =>
        {
            var name = ctx.Request.Query["name"].ToString();
            var last = int.TryParse(ctx.Request.Query["last"], out var l) ? Math.Clamp(l, 1, 500) : 100;
            if (string.Equals(name, "orch-dev", StringComparison.OrdinalIgnoreCase))
            {
                var agyChat = ctx.RequestServices.GetService<AntigravityChatBridgeService>();
                if (agyChat is not null)
                    return Results.Json(new { name = "orch-dev", messages = agyChat.GetThreadTailForApi(last) });
            }
            if (!threads.IsValidThreadName(name))
            {
                return Results.Json(new { ok = false, error = "invalid thread name" }, statusCode: 400);
            }
            var (found, msgs) = threads.ReadLocalThreadTail(name, last);
            if (found) return Results.Json(new { name, messages = msgs });

            var res = await bridge.InvokeQueryAsync("thread", new { name, last }, ct);
            return Results.Json(res.Body, statusCode: res.StatusCode);
        });

        MapDelegatedQueries(app);
    }

    private static void MapDelegatedQueries(WebApplication app)
    {
        app.MapGet("/api/progress", async (HttpContext ctx, IOrchActionBridge bridge, CancellationToken ct) =>
        {
            var last = int.TryParse(ctx.Request.Query["last"], out var l) ? Math.Clamp(l, 1, 80) : 40;
            var res = await bridge.InvokeQueryAsync("progress", new { name = ctx.Request.Query["name"].ToString(), last }, ct);
            return Results.Json(res.Body, statusCode: res.StatusCode);
        });

        app.MapGet("/api/chat-jobs", async (HttpContext ctx, IOrchActionBridge bridge, CancellationToken ct) =>
        {
            var last = int.TryParse(ctx.Request.Query["last"], out var l) ? Math.Clamp(l, 1, 50) : 20;
            var res = await bridge.InvokeQueryAsync("chat-jobs", new { name = ctx.Request.Query["name"].ToString(), last }, ct);
            return Results.Json(res.Body, statusCode: res.StatusCode);
        });

        app.MapGet("/api/chat-search", async (HttpContext ctx, IOrchActionBridge bridge, CancellationToken ct) =>
        {
            var last = int.TryParse(ctx.Request.Query["last"], out var l) ? Math.Clamp(l, 1, 50) : 40;
            var res = await bridge.InvokeQueryAsync("chat-search", new { name = ctx.Request.Query["name"].ToString(), q = ctx.Request.Query["q"].ToString(), last }, ct);
            return Results.Json(res.Body, statusCode: res.StatusCode);
        });

        app.MapGet("/api/prompt-clean", async (HttpContext ctx, IOrchActionBridge bridge, CancellationToken ct) =>
        {
            var res = await bridge.InvokeQueryAsync("prompt-clean-get", new { id = ctx.Request.Query["id"].ToString() }, ct);
            return Results.Json(res.Body, statusCode: res.StatusCode);
        });
    }

    private static void MapWriteApis(WebApplication app)
    {
        app.MapPost("/api/chat-media", async (
            HttpContext ctx,
            OrchMediaService media,
            HubAuditStore audit,
            HubEventBroadcaster broadcaster,
            CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            UploadBody? req;
            try { req = await ctx.Request.ReadFromJsonAsync<UploadBody>(ct); }
            catch { return Results.Json(new { ok = false, error = "invalid upload JSON" }, statusCode: 400); }

            var saved = media.SaveUploadedImage(req?.Name, req?.Mime, req?.Data, session.DisplayName);
            audit.Record(session.DisplayName, session.RemoteIp, "chat-media", saved.Alt ?? "", saved.StatusCode,
                saved.Ok ? $"uploaded {saved.Id?[..12]} ({saved.Bytes}B)" : (saved.Error ?? "failed"));

            if (!saved.Ok) return Results.Json(new { ok = false, error = saved.Error }, statusCode: saved.StatusCode);
            broadcaster.Publish("toast", new { actor = session.DisplayName, message = $"{session.DisplayName} uploaded annotated capture {saved.Alt}" });
            return Results.Json(new
            {
                ok = true,
                media = new { id = saved.Id, mime = saved.Mime, ext = saved.Ext, bytes = saved.Bytes, alt = saved.Alt, url = $"/media/{saved.Id}" }
            });
        });

        app.MapPost("/api/action", HandleActionAsync);
        app.MapPost("/api/antigravity/quota", HandleAntigravityQuotaAsync);
    }

    private static async Task<IResult> HandleAntigravityQuotaAsync(
        HttpContext ctx,
        AntigravityQuotaService svc,
        HubAuditStore audit,
        HubEventBroadcaster broadcaster,
        CancellationToken ct)
    {
        var session = HubAuthMiddleware.GetSession(ctx);
        AntigravityQuotaSaveRequest? req;
        try { req = await ctx.Request.ReadFromJsonAsync<AntigravityQuotaSaveRequest>(ct); }
        catch { return Results.Json(new { ok = false, error = "invalid quota payload" }, statusCode: 400); }
        if (req is null) return Results.Json(new { ok = false, error = "missing body" }, statusCode: 400);
        var (code, body) = await svc.SaveSyncAsync(req, session.DisplayName, ct);
        audit.Record(session.DisplayName, session.RemoteIp, "antigravity-quota-sync", "", code, code == 200 ? "ok" : "error");
        if (code == 200) broadcaster.Publish("state-changed", new { action = "antigravity-quota-sync", actor = session.DisplayName });
        return Results.Json(body, statusCode: code);
    }

    private static async Task<IResult> HandleActionAsync(
        HttpContext ctx,
        IOrchActionBridge bridge,
        PresenceAndLockService locks,
        HubAuditStore audit,
        HubEventBroadcaster broadcaster,
        CancellationToken ct)
    {
        var session = HubAuthMiddleware.GetSession(ctx);
        locks.TouchActivity();

        JsonObject? body;
        try { body = await JsonNode.ParseAsync(ctx.Request.Body, cancellationToken: ct) as JsonObject; }
        catch { return Results.Json(new { ok = false, error = "invalid JSON body" }, statusCode: 400); }

        var action = body?["action"]?.GetValue<string>() ?? "";
        if (!AllowedActions.Contains(action))
        {
            return Results.Json(new { ok = false, error = $"unknown action '{action}'" }, statusCode: 400);
        }

        if (DecisionActions.Contains(action))
        {
            return await HandleDecisionActionAsync(action, body!, session, bridge, locks, audit, ct);
        }

        var target = ExtractTarget(body!);
        if (action is "pause" or "resume")
        {
            var fleetHolds = ctx.RequestServices.GetService<OrchFleetHoldService>();
            if (fleetHolds is not null)
            {
                var holdRes = await fleetHolds.ExecuteAsync(action, ct);
                audit.Record(session.DisplayName, session.RemoteIp, action, target, holdRes.StatusCode, holdRes.Ok ? "ok" : "error");
                if (holdRes.Ok)
                {
                    var cache = ctx.RequestServices.GetService<OrchFileCacheService>();
                    cache?.SetLiveHoldsOverride(holdRes.Holds, DateTime.UtcNow);
                    broadcaster.Publish("holds-updated", new
                    {
                        action,
                        actor = session.DisplayName,
                        holds = holdRes.Holds,
                        paused = holdRes.Paused,
                        keptText = holdRes.KeptText
                    });
                    BroadcastActionEvents(action, target, session.DisplayName, broadcaster);
                }
                return Results.Json(holdRes.Body, statusCode: holdRes.StatusCode);
            }
        }

        if (string.Equals(action, "chat-send", StringComparison.Ordinal)
            && string.Equals(target, "orch-dev", StringComparison.OrdinalIgnoreCase))
        {
            var agyChat = ctx.RequestServices.GetService<AntigravityChatBridgeService>();
            if (agyChat is not null)
            {
                var text = body?["text"]?.GetValue<string>() ?? "";
                var (code, resp) = agyChat.SendAsync(text, session.DisplayName, broadcaster);
                audit.Record(session.DisplayName, session.RemoteIp, "orch-dev-send", "orch-dev", code, code == 202 ? "queued" : "rejected");
                return Results.Json(resp, statusCode: code);
            }
        }

        var res = await bridge.InvokeActionAsync(action, body, session.DisplayName, ct);
        audit.Record(session.DisplayName, session.RemoteIp, action, target, res.StatusCode, res.Ok ? "ok" : "error");
        if (res.Ok) BroadcastActionEvents(action, target, session.DisplayName, broadcaster);
        return Results.Json(res.Body, statusCode: res.StatusCode);
    }

    private static async Task<IResult> HandleDecisionActionAsync(
        string action,
        JsonObject body,
        HubSessionIdentity session,
        IOrchActionBridge bridge,
        PresenceAndLockService locks,
        HubAuditStore audit,
        CancellationToken ct)
    {
        var decisionId = body["id"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(decisionId))
        {
            return Results.Json(new { ok = false, error = "decision id is required" }, statusCode: 400);
        }

        var (acquired, conflict, lease) = await locks.TryAcquireDecisionAsync(decisionId, ct);
        if (!acquired)
        {
            var secs = Math.Max(1, (int)(DateTimeOffset.UtcNow - conflict!.ResolvedUtc).TotalSeconds);
            var msg = $"Already handled ({conflict.Action}) by {conflict.ResolvedBy} {secs}s ago";
            audit.Record(session.DisplayName, session.RemoteIp, action, decisionId, 409, msg);
            return Results.Json(new { ok = false, error = msg, code = "decision_already_resolved", resolvedBy = conflict.ResolvedBy }, statusCode: 409);
        }

        using (lease)
        {
            var res = await bridge.InvokeActionAsync(action, body, session.DisplayName, ct);
            audit.Record(session.DisplayName, session.RemoteIp, action, decisionId, res.StatusCode, res.Ok ? "resolved" : "failed");
            if (res.Ok) locks.MarkDecisionResolved(decisionId, action, session.DisplayName);
            return Results.Json(res.Body, statusCode: res.StatusCode);
        }
    }

    private static IResult ServeIndexAsync(HttpContext ctx, OrchFileCacheService cache, HubOptions options, PresenceAndLockService presence)
    {
        presence.TouchActivity();
        var session = HubAuthMiddleware.GetSession(ctx);
        var port = ctx.Request.Host.Port ?? (ctx.Request.IsHttps ? options.Config.HttpsPort : options.Config.Port);
        var (html, etag) = cache.RenderPageHtml(session, port);
        if (ctx.Request.Headers.IfNoneMatch.ToString() == etag) return Results.StatusCode(304);
        ctx.Response.Headers.ETag = etag;
        ctx.Response.Headers.CacheControl = "no-cache";
        return Results.Content(html, "text/html; charset=utf-8");
    }

    private static IResult ServeCachedJson(HttpContext ctx, CachedTextFile? file, string fallbackJson)
    {
        if (file is null) return Results.Content(fallbackJson, "application/json; charset=utf-8");
        if (ctx.Request.Headers.IfNoneMatch.ToString() == file.ETag) return Results.StatusCode(304);
        ctx.Response.Headers.ETag = file.ETag;
        ctx.Response.Headers.CacheControl = "no-cache";
        return Results.Content(file.Content, "application/json; charset=utf-8");
    }

    private static void BroadcastActionEvents(string action, string target, string actor, HubEventBroadcaster broadcaster)
    {
        broadcaster.Publish("state-changed", new { action, actor });
        if (action == "chat-send")
        {
            broadcaster.Publish("thread-updated", new { thread = target, actor });
            broadcaster.Publish("toast", new { actor, message = $"{actor} sent a message to {target}" });
        }
        else if (action is "pause" or "resume")
        {
            broadcaster.Publish("toast", new { actor, message = $"{actor} {(action == "pause" ? "paused" : "resumed")} the fleet" });
        }
    }

    private static string ExtractTarget(JsonObject body) =>
        body["name"]?.GetValue<string>()
        ?? body["id"]?.GetValue<string>()
        ?? body["run"]?.GetValue<string>()
        ?? body["targetId"]?.GetValue<string>()
        ?? "";

    private sealed record UploadBody(string? Name, string? Mime, string? Data);
}
