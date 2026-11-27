using System.Text;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Storage;

namespace ZomberaOrchHub.Web.Endpoints;

public static class HubEndpoints
{
    public static void Map(WebApplication app)
    {
        MapPublicAssets(app);
        MapAuthRoutes(app);
        MapRealtimeAndMeta(app);
    }

    private static void MapPublicAssets(WebApplication app)
    {
        app.MapGet("/hub/health", (HubOptions options, HubEventBroadcaster broadcaster, PresenceAndLockService presence) =>
            Results.Json(new
            {
                ok = true,
                service = "ZomberaOrchHub",
                version = "1.0.0",
                port = options.Config.Port,
                lan = options.Config.BindLan,
                httpsEnabled = options.Config.HttpsEnabled,
                subscribers = broadcaster.SubscriberCount,
                onlineCount = presence.GetOnlineTeammates().Count
            }));

        app.MapGet("/login", () =>
            Results.Content(EmbeddedAssetProvider.ReadText("login.html"), "text/html; charset=utf-8"));

        app.MapGet("/manifest.webmanifest", () =>
            Results.Content(EmbeddedAssetProvider.ReadText("manifest.webmanifest"), "application/manifest+json; charset=utf-8"));

        app.MapGet("/hub/icon.svg", () =>
            Results.Content(EmbeddedAssetProvider.ReadText("icon.svg"), "image/svg+xml; charset=utf-8"));

        app.MapGet("/hub/hub-client.js", () =>
            Results.Content(EmbeddedAssetProvider.ReadText("hub-client.js"), "application/javascript; charset=utf-8"));

        app.MapGet("/hub/cert.cer", (LocalTlsCertService tls) =>
            Results.Bytes(tls.GetPublicCerBytes(), "application/pkix-cert", "ZomberaOrchHub-LAN.cer"));
    }

    private static void MapAuthRoutes(WebApplication app)
    {
        app.MapPost("/auth/login", async (
            HttpContext ctx,
            HubOptions options,
            HubAuthService auth,
            HubAuditStore audit,
            CancellationToken ct) =>
        {
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (auth.IsRateLimited(ip))
            {
                audit.Record("unknown", ip, "login", "", 429, "rate limited");
                return Results.Json(new { ok = false, error = "Too many failed attempts. Wait 5 minutes." }, statusCode: 429);
            }

            LoginRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<LoginRequest>(ct); }
            catch { return Results.Json(new { ok = false, error = "Invalid login request." }, statusCode: 400); }

            var name = HubAuthService.SanitizeDisplayName(req?.DisplayName ?? "");
            if (!options.VerifyPasscode(req?.Passcode ?? ""))
            {
                auth.RecordFailedLogin(ip);
                audit.Record(name, ip, "login", "", 401, "invalid passcode");
                return Results.Json(new { ok = false, error = "Invalid studio passcode." }, statusCode: 401);
            }

            auth.ClearFailedLogins(ip);
            var isHost = HubAuthService.IsLoopbackRequest(ctx);
            var (identity, cookieVal) = auth.CreateSession(name, isHost, ip);
            ctx.Response.Cookies.Append(HubAuthService.SessionCookieName, cookieVal, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = ctx.Request.IsHttps,
                MaxAge = TimeSpan.FromDays(7),
                Path = "/"
            });
            audit.Record(identity.DisplayName, ip, "login", "", 200, "signed in");
            return Results.Json(new { ok = true, displayName = identity.DisplayName, isHost, csrfToken = identity.CsrfToken });
        });

        app.MapPost("/auth/logout", (HttpContext ctx, PresenceAndLockService presence) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            presence.RemoveUser(session.UserId);
            ctx.Response.Cookies.Delete(HubAuthService.SessionCookieName, new CookieOptions { Path = "/" });
            return Results.Json(new { ok = true });
        });
    }

    private static void MapRealtimeAndMeta(WebApplication app)
    {
        app.MapGet("/api/presence", (PresenceAndLockService presence) =>
            Results.Json(new { ok = true, users = presence.GetOnlineTeammates() }));

        app.MapPost("/api/presence", async (HttpContext ctx, PresenceAndLockService presence, CancellationToken ct) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            PresenceRequest? req = null;
            try { req = await ctx.Request.ReadFromJsonAsync<PresenceRequest>(ct); } catch { }
            var users = presence.Heartbeat(session, req?.Tab, req?.System);
            return Results.Json(new { ok = true, users });
        });

        app.MapGet("/api/hub/me", (HttpContext ctx) =>
        {
            var session = HubAuthMiddleware.GetSession(ctx);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { ok = true, displayName = session.DisplayName, isHost = session.IsHost, csrfToken = session.CsrfToken });
        });

        app.MapGet("/api/hub/info", (HubOptions options, PresenceAndLockService presence) =>
            Results.Json(new
            {
                ok = true,
                machineName = Environment.MachineName,
                lanIps = options.GetLanIpv4Addresses(),
                lanUrl = options.GetPrimaryLanUrl(https: false),
                httpsUrl = options.Config.HttpsEnabled ? options.GetPrimaryLanUrl(https: true) : null,
                users = presence.GetOnlineTeammates()
            }));

        app.MapGet("/api/hub/audit", (HttpContext ctx, HubAuditStore audit) =>
        {
            var limit = int.TryParse(ctx.Request.Query["limit"], out var n) ? Math.Clamp(n, 1, 200) : 50;
            return Results.Json(new { ok = true, entries = audit.ReadRecent(limit) });
        });

        app.MapGet("/api/events", StreamEventsAsync);
    }

    private static async Task StreamEventsAsync(
        HttpContext ctx,
        HubEventBroadcaster broadcaster,
        PresenceAndLockService presence,
        CancellationToken ct)
    {
        var session = HubAuthMiddleware.GetSession(ctx);
        presence.TouchActivity();
        ctx.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";

        var (subId, reader) = broadcaster.Subscribe();
        try
        {
            var hello = HubEventBroadcaster.FormatSseFrame(
                new HubEventMessage("hello", new { user = session.DisplayName, seq = broadcaster.Sequence }, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")),
                broadcaster.Sequence);
            await ctx.Response.WriteAsync(hello, Encoding.UTF8, ct);
            await ctx.Response.Body.FlushAsync(ct);

            long eventId = broadcaster.Sequence;
            while (!ct.IsCancellationRequested)
            {
                using var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                pingCts.CancelAfter(TimeSpan.FromSeconds(20));
                try
                {
                    if (await reader.WaitToReadAsync(pingCts.Token))
                    {
                        while (reader.TryRead(out var msg))
                        {
                            var frame = HubEventBroadcaster.FormatSseFrame(msg, ++eventId);
                            await ctx.Response.WriteAsync(frame, Encoding.UTF8, ct);
                        }
                        await ctx.Response.Body.FlushAsync(ct);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    await ctx.Response.WriteAsync(": keepalive\n\n", Encoding.UTF8, ct);
                    await ctx.Response.Body.FlushAsync(ct);
                }
            }
        }
        catch (OperationCanceledException) { /* client disconnected */ }
        finally
        {
            broadcaster.Unsubscribe(subId);
        }
    }

    private sealed record LoginRequest(string? DisplayName, string? Passcode);
    private sealed record PresenceRequest(string? Tab, string? System);
}
