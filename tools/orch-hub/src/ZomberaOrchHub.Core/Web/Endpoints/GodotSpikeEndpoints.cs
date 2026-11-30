// GodotSpikeEndpoints.cs — Minimal API endpoints for launching the Godot 4.7.2 desktop client
// (Run-GodotSpike.cmd) and proxying live telemetry & safe control commands to its loopback bridge (:8794).

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Web.Endpoints;

public static class GodotSpikeEndpoints
{
    public const int DefaultBridgePort = 8794;
    private const int ProbeTimeoutMs = 800;
    private const int CommandTimeoutMs = 2500;
    private const int PlaytestProbeTimeoutMs = 4500;
    private const string FallbackLauncherPath = @"A:\Zombera\tools\godot-spike\Run-GodotSpike.cmd";

    private static readonly HashSet<string> AllowedCommands = new(StringComparer.OrdinalIgnoreCase)
        { "camera", "atmosphere", "scenario" };

    private static readonly HttpClient BridgeHttp = new() { Timeout = TimeSpan.FromSeconds(6) };

    public static void Map(WebApplication app) => app.MapGodotSpikeEndpoints();

    public static WebApplication MapGodotSpikeEndpoints(this WebApplication app, int bridgePort = DefaultBridgePort)
    {
        var port = bridgePort > 0 ? bridgePort : DefaultBridgePort;
        var baseUrl = $"http://127.0.0.1:{port}";

        app.MapGet("/api/godot/status", (HttpContext ctx, HubOptions options, CancellationToken ct) =>
            HandleStatusAsync(ctx, options, port, baseUrl, ct));
        app.MapPost("/api/godot/launch", (HttpContext ctx, HubOptions options, CancellationToken ct) =>
            HandleLaunchAsync(ctx, options, baseUrl, ct));
        app.MapPost("/api/godot/command", (HttpContext ctx, CancellationToken ct) =>
            HandleCommandAsync(ctx, port, baseUrl, ct));
        app.MapGet("/api/godot/playtest/state", (HttpContext ctx, CancellationToken ct) =>
            HandlePlaytestStateAsync(ctx, port, baseUrl, ct));
        app.MapPost("/api/godot/playtest/action", (HttpContext ctx, CancellationToken ct) =>
            HandlePlaytestPostAsync(ctx, port, baseUrl, "playtest/action", requireActionField: true, CommandTimeoutMs, ct));
        app.MapPost("/api/godot/playtest/probe", (HttpContext ctx, CancellationToken ct) =>
            HandlePlaytestPostAsync(ctx, port, baseUrl, "playtest/probe", requireActionField: false, PlaytestProbeTimeoutMs, ct));

        return app;
    }

    private static async Task<IResult> HandleStatusAsync(
        HttpContext ctx, HubOptions options, int port, string baseUrl, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var launcherAvailable = File.Exists(ResolveLauncherPath(options));
        var (running, state) = await ProbeStateAsync(baseUrl, ct);
        return Results.Json(new { ok = true, running, bridgePort = port, bridgeUrl = baseUrl, launcherAvailable, state });
    }

    private static async Task<IResult> HandleLaunchAsync(
        HttpContext ctx, HubOptions options, string baseUrl, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (await ProbeHealthAsync(baseUrl, ct))
            return Results.Json(new { ok = true, launched = false, alreadyRunning = true, bridgeUrl = baseUrl });

        var launcherPath = ResolveLauncherPath(options);
        if (!File.Exists(launcherPath))
            return Results.Json(
                new { ok = false, launched = false, alreadyRunning = false, bridgeUrl = baseUrl, error = "Run-GodotSpike.cmd not found." },
                statusCode: StatusCodes.Status404NotFound);

        try
        {
            var spikeDir = Path.GetDirectoryName(launcherPath) ?? options.Config.RepoRoot;
            using var _ = Process.Start(new ProcessStartInfo
            {
                FileName = launcherPath,
                WorkingDirectory = spikeDir,
                UseShellExecute = true
            });
            return Results.Json(new { ok = true, launched = true, alreadyRunning = false, bridgeUrl = baseUrl });
        }
        catch (Exception ex)
        {
            return Results.Json(
                new { ok = false, launched = false, alreadyRunning = false, bridgeUrl = baseUrl, error = ex.Message },
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }

    private static async Task<IResult> HandleCommandAsync(HttpContext ctx, int port, string baseUrl, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var (ok, error, action, payloadJson) = await ParseCommandRequestAsync(ctx.Request, ct);
        if (!ok)
            return Results.Json(new { ok = false, error }, statusCode: StatusCodes.Status400BadRequest);

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(CommandTimeoutMs);
            using var content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
            using var resp = await BridgeHttp.PostAsync($"{baseUrl}/{action}", content, timeoutCts.Token);
            var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            return Results.Json(
                new { ok = resp.IsSuccessStatusCode, action, bridgeStatus = (int)resp.StatusCode, result = TryParseJson(body) },
                statusCode: resp.IsSuccessStatusCode ? StatusCodes.Status200OK : (int)resp.StatusCode);
        }
        catch
        {
            return Results.Json(
                new { ok = false, running = false, action, error = $"Godot 4 bridge is not reachable on port {port}." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> HandlePlaytestStateAsync(
        HttpContext ctx, int port, string baseUrl, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(CommandTimeoutMs);
            using var resp = await BridgeHttp.GetAsync($"{baseUrl}/playtest/state", timeoutCts.Token);
            var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            return Results.Json(
                new { ok = resp.IsSuccessStatusCode, running = true, bridgePort = port, bridgeStatus = (int)resp.StatusCode, state = TryParseJson(body) },
                statusCode: resp.IsSuccessStatusCode ? StatusCodes.Status200OK : (int)resp.StatusCode);
        }
        catch
        {
            return Results.Json(
                new { ok = false, running = false, bridgePort = port, route = "playtest/state", error = $"Godot 4 bridge is not reachable on port {port}." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> HandlePlaytestPostAsync(
        HttpContext ctx, int port, string baseUrl, string route, bool requireActionField, int timeoutMs, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var (ok, error, bodyJson) = await ParsePlaytestBodyAsync(ctx.Request, requireActionField, ct);
        if (!ok)
            return Results.Json(new { ok = false, route, error }, statusCode: StatusCodes.Status400BadRequest);

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);
            using var content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
            using var resp = await BridgeHttp.PostAsync($"{baseUrl}/{route}", content, timeoutCts.Token);
            var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            return Results.Json(
                new { ok = resp.IsSuccessStatusCode, running = true, bridgePort = port, route, bridgeStatus = (int)resp.StatusCode, result = TryParseJson(body) },
                statusCode: resp.IsSuccessStatusCode ? StatusCodes.Status200OK : (int)resp.StatusCode);
        }
        catch
        {
            return Results.Json(
                new { ok = false, running = false, bridgePort = port, route, error = $"Godot 4 bridge is not reachable on port {port}." },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<(bool Ok, string Error, string BodyJson)> ParsePlaytestBodyAsync(
        HttpRequest req, bool requireActionField, CancellationToken ct)
    {
        string raw;
        using (var reader = new StreamReader(req.Body, Encoding.UTF8, leaveOpen: true))
            raw = await reader.ReadToEndAsync(ct);

        if (string.IsNullOrWhiteSpace(raw))
            return requireActionField
                ? (false, "Missing required JSON body with 'action' field.", "{}")
                : (true, "", "{}");

        JsonDocument doc;
        try { doc = JsonDocument.Parse(raw); }
        catch { return (false, "Invalid JSON payload.", "{}"); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (false, "Request body must be a JSON object.", "{}");
            if (requireActionField)
            {
                if (!root.TryGetProperty("action", out var actEl) || actEl.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(actEl.GetString()))
                    return (false, "Missing required non-empty 'action' field.", "{}");
            }
            return (true, "", root.GetRawText());
        }
    }

    internal static string ResolveLauncherPath(HubOptions options)
    {
        var repoLauncher = Path.Combine(options.Config.RepoRoot, "tools", "godot-spike", "Run-GodotSpike.cmd");
        if (File.Exists(repoLauncher)) return repoLauncher;
        return File.Exists(FallbackLauncherPath) ? FallbackLauncherPath : repoLauncher;
    }

    private static async Task<bool> ProbeHealthAsync(string baseUrl, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ProbeTimeoutMs);
            using var resp = await BridgeHttp.GetAsync($"{baseUrl}/health", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    private static async Task<(bool Running, JsonElement? State)> ProbeStateAsync(string baseUrl, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ProbeTimeoutMs);
            using var resp = await BridgeHttp.GetAsync($"{baseUrl}/state", cts.Token);
            if (!resp.IsSuccessStatusCode) return (false, null);
            return (true, TryParseJson(await resp.Content.ReadAsStringAsync(cts.Token)));
        }
        catch { return (false, null); }
    }

    private static async Task<(bool Ok, string Error, string Action, string PayloadJson)> ParseCommandRequestAsync(
        HttpRequest req, CancellationToken ct)
    {
        JsonDocument doc;
        try { doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct); }
        catch { return (false, "Invalid command JSON payload.", "", "{}"); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (false, "Command body must be a JSON object.", "", "{}");
            if (!root.TryGetProperty("action", out var actEl) || actEl.ValueKind != JsonValueKind.String)
                return (false, "Missing required 'action' field.", "", "{}");

            var action = (actEl.GetString() ?? "").Trim().ToLowerInvariant();
            if (!AllowedCommands.Contains(action))
                return (false, "Unsupported action. Allowed: camera, atmosphere, scenario.", "", "{}");

            if (root.TryGetProperty("payload", out var payloadEl) && payloadEl.ValueKind != JsonValueKind.Null)
                return payloadEl.ValueKind == JsonValueKind.Object
                    ? (true, "", action, payloadEl.GetRawText())
                    : (false, "'payload' must be a JSON object.", "", "{}");

            return (true, "", action, root.GetRawText());
        }
    }

    private static JsonElement? TryParseJson(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try { using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone(); }
        catch { return null; }
    }
}
