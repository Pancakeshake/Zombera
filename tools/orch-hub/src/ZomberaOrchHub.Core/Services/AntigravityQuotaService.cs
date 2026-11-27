using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record AntigravityQuotaSaveRequest(
    double? Left5h,
    double? LeftWeekly,
    string? Resets5hUtc,
    string? ResetsWeeklyUtc);

public sealed class AntigravityQuotaService
{
    private const double DefaultUpp5h = 0.25;
    private const double DefaultUppWeekly = 0.75;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HubOptions _options;

    public AntigravityQuotaService(HubOptions options) => _options = options;

    public string AnchorPath => Path.Combine(_options.HubDataDir, "antigravity-quota-anchor.json");
    private string UsagePath => Path.Combine(_options.Config.StateRoot, "usage", "antigravity-usage.json");
    private string CollectorScript => Path.Combine(_options.Config.RepoRoot, "scripts", "orch", "orch_antigravity_usage.mjs");

    public async Task<(int StatusCode, object Body)> SaveSyncAsync(
        AntigravityQuotaSaveRequest req,
        string actor,
        CancellationToken ct)
    {
        if (req.Left5h is null && req.LeftWeekly is null)
            return (400, new { ok = false, error = "Enter at least one percentage (5h or weekly % left)." });
        if (req.Left5h is < 0 or > 100 || req.LeftWeekly is < 0 or > 100)
            return (400, new { ok = false, error = "Percentage must be between 0 and 100." });

        var (units5h, units7d, rollsOff5h) = ReadCurrentUnits();
        var prev = ReadExistingAnchor();
        var nowUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        var w5 = BuildWindowAnchor(req.Left5h, req.Resets5hUtc, prev.W5, units5h, DefaultUpp5h, rollsOff5h);
        var wk = BuildWindowAnchor(req.LeftWeekly, req.ResetsWeeklyUtc, prev.Wk, units7d, DefaultUppWeekly, "");

        var anchor = new
        {
            version = 1,
            asOfUtc = nowUtc,
            source = $"synced by {actor}",
            window5h = w5,
            weekly = wk
        };

        Directory.CreateDirectory(_options.HubDataDir);
        var json = JsonSerializer.Serialize(anchor, JsonOpts) + "\n";
        File.WriteAllText(AnchorPath, json, new UTF8Encoding(false));

        var freshJson = await RunCollectorRefreshAsync(ct);
        JsonElement? usageEl = null;
        string chipVal = FormatChip(w5?.LeftPercent, wk?.LeftPercent);
        string qLevel = ComputeLevel(w5?.LeftPercent, wk?.LeftPercent);

        if (!string.IsNullOrWhiteSpace(freshJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(freshJson);
                usageEl = doc.RootElement.Clone();
                TryWriteUsageCache(freshJson);
            }
            catch { }
        }

        return (200, new
        {
            ok = true,
            anchorPath = AnchorPath,
            chipValue = chipVal,
            quotaLevel = qLevel,
            anchor,
            usage = usageEl
        });
    }

    private (double Units5h, double Units7d, string RollsOff5h) ReadCurrentUnits()
    {
        using var doc = WorldSeedParser.TryParseFile(UsagePath, 512L * 1024L);
        if (doc is null) return (0, 0, "");
        var root = doc.RootElement;
        double u5 = root.TryGetProperty("window5h", out var w5) ? WorldSeedParser.GetDouble(w5, "quotaUnits") : 0;
        double u7 = root.TryGetProperty("week", out var wk) ? WorldSeedParser.GetDouble(wk, "quotaUnits") : 0;
        string ro = root.TryGetProperty("window5h", out var w5b) ? WorldSeedParser.GetStr(w5b, "rollsOffUtc") : "";
        return (u5, u7, ro);
    }

    private (WindowAnchor? W5, WindowAnchor? Wk) ReadExistingAnchor()
    {
        using var doc = WorldSeedParser.TryParseFile(AnchorPath, 128L * 1024L);
        if (doc is null) return (null, null);
        var root = doc.RootElement;
        return (ReadWin(root, "window5h"), ReadWin(root, "weekly"));
    }

    private static WindowAnchor? ReadWin(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Object) return null;
        if (!el.TryGetProperty("leftPercent", out var lp) || lp.ValueKind != JsonValueKind.Number) return null;
        return new WindowAnchor(
            LeftPercent: Math.Round(lp.GetDouble(), 1),
            UsedPercent: Math.Round(WorldSeedParser.GetDouble(el, "usedPercent"), 1),
            ResetsAt: WorldSeedParser.GetStr(el, "resetsAt"),
            UnitsAtAnchor: WorldSeedParser.GetDouble(el, "unitsAtAnchor"),
            UnitsPerPct: WorldSeedParser.GetDouble(el, "unitsPerPct"));
    }

    private static WindowAnchor? BuildWindowAnchor(
        double? leftReq,
        string? resetsReq,
        WindowAnchor? prev,
        double unitsNow,
        double defaultUpp,
        string fallbackReset)
    {
        if (leftReq is null) return prev;
        double left = Math.Round(Math.Clamp(leftReq.Value, 0, 100), 1);
        double used = Math.Round(100.0 - left, 1);
        double upp = prev is { UnitsPerPct: > 0.001 } ? prev.UnitsPerPct : defaultUpp;
        if (used >= 5.0 && unitsNow > 0.05)
        {
            upp = Math.Round(Math.Clamp(unitsNow / used, 0.02, 50.0), 4);
        }
        string resetsAt = !string.IsNullOrWhiteSpace(resetsReq)
            ? resetsReq.Trim()
            : (!string.IsNullOrWhiteSpace(prev?.ResetsAt) ? prev!.ResetsAt : fallbackReset);
        return new WindowAnchor(left, used, resetsAt, Math.Round(unitsNow, 3), upp);
    }

    private async Task<string?> RunCollectorRefreshAsync(CancellationToken ct)
    {
        if (!File.Exists(CollectorScript)) return null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "node",
                Arguments = $"\"{CollectorScript}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.Environment["ORCH_AGY_QUOTA_ANCHOR"] = AnchorPath;
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            await proc.WaitForExitAsync(cts.Token);
            var txt = await stdoutTask;
            return proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(txt) ? txt : null;
        }
        catch { return null; }
    }

    private void TryWriteUsageCache(string json)
    {
        try
        {
            var dir = Path.GetDirectoryName(UsagePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(UsagePath, json, new UTF8Encoding(false));
        }
        catch { /* best effort when repo artifacts\orch has restrictive ACLs */ }
    }

    private static string FormatChip(double? l5, double? lw)
    {
        if (l5.HasValue && lw.HasValue) return $"{FmtPct(l5.Value)} 5h · {FmtPct(lw.Value)} wk";
        if (l5.HasValue) return $"{FmtPct(l5.Value)} 5h left";
        if (lw.HasValue) return $"{FmtPct(lw.Value)} wk left";
        return "sync % · 5h / wk";
    }

    private static string FmtPct(double v) => v.ToString("0.#", CultureInfo.InvariantCulture) + "%";

    private static string ComputeLevel(double? l5, double? lw)
    {
        double? low = (l5, lw) switch
        {
            (not null, not null) => Math.Min(l5.Value, lw.Value),
            (not null, null) => l5.Value,
            (null, not null) => lw.Value,
            _ => null
        };
        if (low is null) return "";
        return low.Value < 10 ? "crit" : (low.Value < 20 ? "warn" : "ok");
    }

    private sealed record WindowAnchor(
        [property: JsonPropertyName("leftPercent")] double LeftPercent,
        [property: JsonPropertyName("usedPercent")] double UsedPercent,
        [property: JsonPropertyName("resetsAt")] string ResetsAt,
        [property: JsonPropertyName("unitsAtAnchor")] double UnitsAtAnchor,
        [property: JsonPropertyName("unitsPerPct")] double UnitsPerPct);
}
