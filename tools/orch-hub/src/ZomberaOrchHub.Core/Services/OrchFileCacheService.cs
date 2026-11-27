using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record CachedTextFile(string Content, string ETag, DateTime LastWriteUtc, long Length);

public sealed class OrchFileCacheService : IDisposable
{
    private sealed record LiveHoldsOverride(JsonElement Holds, string HoldsJson, string[] Names, DateTime UpdatedUtc, int Version);

    private readonly HubOptions _options;
    private readonly HubEventBroadcaster _broadcaster;
    private readonly ConcurrentDictionary<string, CachedTextFile> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, long> _lastPushTicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = new();
    private volatile LiveHoldsOverride? _holdsOverride;
    private int _holdsVersion;
    private bool _disposed;

    public OrchFileCacheService(HubOptions options, HubEventBroadcaster broadcaster)
    {
        _options = options;
        _broadcaster = broadcaster;
        StartWatchers();
    }

    private string UsageDir => Path.Combine(_options.Config.StateRoot, "usage");

    public void SetLiveHoldsOverride(JsonElement holdsElement, DateTime updatedUtc)
    {
        var cloned = holdsElement.Clone();
        var names = new List<string>();
        if (cloned.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in cloned.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var n))
                {
                    var s = n.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) names.Add(s);
                }
            }
        }
        var ver = Interlocked.Increment(ref _holdsVersion);
        _holdsOverride = new LiveHoldsOverride(cloned, cloned.GetRawText(), [.. names], updatedUtc, ver);
    }

    public CachedTextFile? ReadUsageFile(string fileName) =>
        ReadCachedText(Path.Combine(UsageDir, fileName));

    public CachedTextFile? ReadServeStateWithLiveHolds()
    {
        var file = ReadUsageFile("serve-state.json");
        var ov = _holdsOverride;
        if (file is null || ov is null || file.LastWriteUtc >= ov.UpdatedUtc) return file;

        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(file.Content) is System.Text.Json.Nodes.JsonObject obj)
            {
                obj["holds"] = System.Text.Json.Nodes.JsonNode.Parse(ov.HoldsJson);
                obj["paused"] = ov.Names.Length > 0;
                var namesArr = new System.Text.Json.Nodes.JsonArray();
                foreach (var n in ov.Names) namesArr.Add(n);
                obj["pausedNames"] = namesArr;
                var patched = obj.ToJsonString();
                var etag = ComputeEtag($"{file.ETag}:h{ov.Version}");
                return new CachedTextFile(patched, etag, ov.UpdatedUtc, patched.Length);
            }
        }
        catch { }
        return file;
    }

    public (string Html, string ETag) RenderPageHtml(HubSessionIdentity session, int port)
    {
        var indexPath = Path.Combine(UsageDir, "index.html");
        var cached = ReadCachedText(indexPath);
        if (cached is null)
        {
            var ph = BuildPlaceholderHtml(session, port);
            return (ph, $"W/\"placeholder-{session.UserId}\"");
        }

        var ov = _holdsOverride;
        var holdsJson = ov is not null && cached.LastWriteUtc < ov.UpdatedUtc ? ov.HoldsJson : null;
        var html = TransformServedHtml(cached.Content, session, port, holdsJson);
        var holdTag = holdsJson is not null ? $":h{ov!.Version}" : "";
        var etag = ComputeEtag($"{cached.ETag}:{session.UserId}:{session.CsrfToken[..8]}:{_options.Config.HttpsEnabled}{holdTag}");
        return (html, etag);
    }

    public object BuildLiveDelta(int sinceSeq)
    {
        var live = ReadUsageFile("live.json");
        var ov = _holdsOverride;
        if (live is null)
        {
            var fallbackChanged = new Dictionary<string, object>();
            if (ov is not null) fallbackChanged["holds"] = ov.Holds.Clone();
            return new { seq = 0, generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"), changed = fallbackChanged };
        }

        try
        {
            using var curDoc = JsonDocument.Parse(live.Content);
            var cur = curDoc.RootElement;
            var seq = cur.TryGetProperty("seq", out var sProp) && sProp.TryGetInt32(out var sv) ? sv : 0;
            var genUtc = cur.TryGetProperty("generatedUtc", out var gProp) ? (gProp.GetString() ?? "") : "";
            var ovActive = ov is not null && live.LastWriteUtc < ov.UpdatedUtc;

            if (sinceSeq == seq && seq > 0 && !ovActive)
            {
                return new { seq, generatedUtc = genUtc, changed = new Dictionary<string, object>() };
            }

            var prevHashes = ReadPrevHashesIfMatching(sinceSeq);
            var curHashes = ReadHashesMap(cur);
            var sendAll = sinceSeq <= 0 || prevHashes is null;
            var changed = new Dictionary<string, JsonElement>();

            if (sinceSeq != seq && cur.TryGetProperty("sections", out var secs) && secs.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in secs.EnumerateObject())
                {
                    var key = prop.Name;
                    curHashes.TryGetValue(key, out var curHash);
                    if (sendAll || !prevHashes!.TryGetValue(key, out var oldHash) || oldHash != curHash)
                    {
                        changed[key] = prop.Value.Clone();
                    }
                }
            }
            if (ovActive) changed["holds"] = ov!.Holds.Clone();
            return new { seq, generatedUtc = genUtc, changed };
        }
        catch
        {
            return new { seq = 0, generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"), changed = new Dictionary<string, object>() };
        }
    }

    private string TransformServedHtml(string html, HubSessionIdentity session, int port, string? liveHoldsJson)
    {
        var lanUrl = _options.Config.BindLan ? _options.GetPrimaryLanUrl(https: false) : "";
        var httpsUrl = _options.Config.HttpsEnabled ? _options.GetPrimaryLanUrl(https: true) : "";
        var ctrlJson = JsonSerializer.Serialize(new { token = session.CsrfToken, port });
        var userJson = JsonSerializer.Serialize(new
        {
            userId = session.UserId,
            displayName = session.DisplayName,
            isHost = session.IsHost,
            lanUrl,
            httpsUrl,
            hubVersion = "1.0.0"
        });
        var holdsAssign = liveHoldsJson is not null ? $"window.__ORCH_LIVE_HOLDS__={liveHoldsJson};" : "";
        var headInject = "<link rel=\"manifest\" href=\"/manifest.webmanifest\">"
            + $"<script>window.__ORCH_CTRL__={ctrlJson};window.__ORCH_USER__={userJson};{holdsAssign}</script>";

        if (!html.Contains("window.__ORCH_CTRL__={", StringComparison.Ordinal))
        {
            var at = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            html = at >= 0 ? html[..at] + headInject + html[at..] : headInject + html;
            html = ApplyServedModeReplacements(html);
        }

        const string hubScript = "<script src=\"/hub/hub-client.js\" defer></script>";
        var bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return bodyEnd >= 0 ? html[..bodyEnd] + hubScript + html[bodyEnd..] : html + hubScript;
    }

    private static string ApplyServedModeReplacements(string html)
    {
        html = html.Replace("<span class=\"serve-note\" id=\"serve-note\">start orch serve to enable actions</span>", "");
        html = html.Replace("id=\"pause-btn\" title=\"stops new runs; running ones finish\" disabled",
            "id=\"pause-btn\" title=\"stops new runs; running ones finish\"");
        html = html.Replace("id=\"resume-btn\" title=\"lifts only holds set from this dashboard\" disabled",
            "id=\"resume-btn\" title=\"lifts only holds set from this dashboard\"");
        html = html.Replace("id=\"dispatch-send\" title=\"queued for GrandPlan; nothing starts here\" disabled",
            "id=\"dispatch-send\" title=\"queued for GrandPlan; nothing starts here\"");
        foreach (var id in new[] { "chat-dispatch-suggest", "chat-dispatch-send", "chat-dispatch-pick", "chat-dispatch-fresh" })
        {
            html = html.Replace($"id=\"{id}\" disabled", $"id=\"{id}\"");
        }
        html = html.Replace("\"serverMode\":false", "\"serverMode\":true");
        html = html.Replace("data-chat-server=\"false\"", "data-chat-server=\"true\"");
        html = html.Replace("data-chat-mode=\"static\" id=\"chat-send\">Copy command", "data-chat-mode=\"server\" id=\"chat-send\">Send");
        html = html.Replace("data-chat-mode=\"static\">Static page · Copy command copies the orch chat line",
            "data-chat-mode=\"server\">Enter sends · Shift+Enter adds a line");
        html = html.Replace("<span class=\"chat-head-status\" id=\"chat-head-status\">",
            "<span class=\"chat-head-status\" id=\"chat-head-status\" hidden>");
        html = html.Replace("<span class=\"chat-head-offline\" id=\"chat-head-offline\">actions off — orch serve not running</span>",
            "<span class=\"chat-head-offline\" id=\"chat-head-offline\" hidden></span>");
        return html;
    }

    private string BuildPlaceholderHtml(HubSessionIdentity session, int port)
    {
        var ctrlJson = JsonSerializer.Serialize(new { token = session.CsrfToken, port });
        return "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>ORCH / LAB - preparing</title>"
            + $"<script>window.__ORCH_CTRL__={ctrlJson};</script></head>"
            + "<body><main><h1>Zombera Orch Hub</h1><p>Preparing dashboard snapshot...</p></main>"
            + "<script src=\"/hub/hub-client.js\" defer></script></body></html>";
    }

    private Dictionary<string, string>? ReadPrevHashesIfMatching(int sinceSeq)
    {
        if (sinceSeq <= 0) return null;
        var prev = ReadUsageFile("live.prev.json");
        if (prev is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(prev.Content);
            var root = doc.RootElement;
            if (!root.TryGetProperty("seq", out var sp) || !sp.TryGetInt32(out var pSeq) || pSeq != sinceSeq) return null;
            return ReadHashesMap(root);
        }
        catch { return null; }
    }

    private static Dictionary<string, string> ReadHashesMap(JsonElement root)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("hashes", out var h) || h.ValueKind != JsonValueKind.Object) return map;
        foreach (var p in h.EnumerateObject()) map[p.Name] = p.Value.GetString() ?? "";
        return map;
    }

    private CachedTextFile? ReadCachedText(string fullPath)
    {
        if (!File.Exists(fullPath)) return null;
        try
        {
            var fi = new FileInfo(fullPath);
            if (_cache.TryGetValue(fullPath, out var existing)
                && existing.LastWriteUtc == fi.LastWriteTimeUtc
                && existing.Length == fi.Length)
            {
                return existing;
            }

            using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var text = sr.ReadToEnd();
            var etag = ComputeEtag($"{fullPath}:{fi.LastWriteTimeUtc.Ticks}:{fi.Length}");
            var item = new CachedTextFile(text, etag, fi.LastWriteTimeUtc, fi.Length);
            _cache[fullPath] = item;
            return item;
        }
        catch { return _cache.TryGetValue(fullPath, out var fallback) ? fallback : null; }
    }

    private void StartWatchers()
    {
        TryAddWatcher(UsageDir, "*.json", OnUsageFileChanged);
        TryAddWatcher(UsageDir, "index.html", OnUsageFileChanged);
        TryAddWatcher(_options.Config.StateRoot, "state.json", (_, _) => BroadcastDebounced("state-changed"));
        TryAddWatcher(Path.Combine(_options.Config.StateRoot, "threads"), "*.jsonl", (_, _) => BroadcastDebounced("thread-updated"));
    }

    private void TryAddWatcher(string dir, string filter, FileSystemEventHandler handler)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            var w = new FileSystemWatcher(dir, filter)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            w.Changed += handler;
            w.Created += handler;
            w.Renamed += (s, e) => handler(s, e);
            _watchers.Add(w);
        }
        catch { /* non-fatal */ }
    }

    private void OnUsageFileChanged(object sender, FileSystemEventArgs e)
    {
        _cache.TryRemove(e.FullPath, out _);
        var name = (e.Name ?? "").ToLowerInvariant();
        if (name == "live.json") BroadcastDebounced("live-changed");
        else if (name == "serve-state.json") BroadcastDebounced("state-changed");
        else if (name == "highlights.json") BroadcastDebounced("highlights-changed");
    }

    private void BroadcastDebounced(string eventName)
    {
        var now = Environment.TickCount64;
        var last = _lastPushTicks.GetOrAdd(eventName, 0);
        if (now - last < 250) return;
        _lastPushTicks[eventName] = now;
        _broadcaster.Publish(eventName, new { ok = true });
    }

    private static string ComputeEtag(string seed)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..16].ToLowerInvariant();
        return $"W/\"{hash}\"";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var w in _watchers) { try { w.Dispose(); } catch { } }
        _watchers.Clear();
    }
}
