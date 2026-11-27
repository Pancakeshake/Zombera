using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ZomberaOrchHub.Services;

public sealed record ClaudePlanItem(string Content, string Status);

public sealed record ClaudeSessionSummary(
    string Id,
    string Title,
    string Status,
    bool Running,
    int AgeSeconds,
    string LastUtc,
    string ActiveTool,
    string Summary,
    int ActiveSubagents,
    IReadOnlyList<ClaudePlanItem> Checklist);

public sealed partial class ClaudeSessionReaderService
{
    private const int TailMaxBytes = 3 * 1024 * 1024;
    private static readonly Regex CustomTitleRx = new(@"""customTitle""\s*:\s*""((?:[^""\\]|\\.)*)""", RegexOptions.Compiled);
    private static readonly Regex PlanArrayRx = new(@"""(?:items|todos)""\s*:\s*(\[\s*\{[^\]]*?""content""[^\]]*?\])", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRx = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex WaitingTextRx = new(@"heavy=wait|waiting for|CPU is at", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _sync = new();
    private IReadOnlyList<ClaudeSessionSummary>? _cache;
    private DateTime _cacheUtc = DateTime.MinValue;

    public string SessionsDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects", "A--Zombera");

    public string? DesktopSessionsDirectory { get; set; }

    public IReadOnlyList<ClaudeSessionSummary> GetLiveSessions(int maxSessions = 8, int maxAgeMinutes = 45, int cacheSeconds = 3)
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            if (_cache is not null && (now - _cacheUtc).TotalSeconds < cacheSeconds)
            {
                return _cache;
            }
        }

        if (!Directory.Exists(SessionsDirectory)) return Array.Empty<ClaudeSessionSummary>();

        var cutoff = now.AddMinutes(-maxAgeMinutes);
        var files = new DirectoryInfo(SessionsDirectory)
            .EnumerateFiles("*.jsonl", SearchOption.TopDirectoryOnly)
            .Where(f => f.LastWriteTimeUtc >= cutoff)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(maxSessions)
            .ToList();

        var results = new List<ClaudeSessionSummary>(files.Count);
        foreach (var file in files)
        {
            var summary = SummarizeSessionFile(file, now);
            if (summary is not null) results.Add(summary);
        }

        lock (_sync)
        {
            _cache = results;
            _cacheUtc = now;
        }
        return results;
    }

    public ClaudeSessionSummary? SummarizeSessionFile(FileInfo file, DateTime nowUtc)
    {
        var id = Path.GetFileNameWithoutExtension(file.Name);
        var ageSec = Math.Max(0, (int)Math.Round((nowUtc - file.LastWriteTimeUtc).TotalSeconds));
        var tail = ReadTailText(file.FullName, TailMaxBytes);
        if (string.IsNullOrWhiteSpace(tail)) return null;

        var title = ExtractCustomTitle(tail, file.FullName);
        var checklist = ExtractChecklist(tail);
        var (lastText, lastTool, lastDetail, wrappedUp) = ExtractRecentAssistantState(tail);
        var subagents = CountActiveSubagents(file.DirectoryName ?? "", id, nowUtc);

        var isWaiting = lastTool == "Monitor" || WaitingTextRx.IsMatch(lastText);
        var isRunning = !wrappedUp && (ageSec <= 900 || subagents > 0);
        var status = wrappedUp ? "Completed"
            : (isWaiting && ageSec > 120) ? "Waiting"
            : isRunning ? "Running"
            : "Idle";

        var finalTitle = !string.IsNullOrWhiteSpace(title)
            ? title
            : $"Claude session {(id.Length >= 8 ? id[..8] : id)}";
        var toolText = !string.IsNullOrWhiteSpace(lastDetail) ? $"{lastTool}: {lastDetail}" : lastTool;

        return new ClaudeSessionSummary(
            id,
            finalTitle,
            status,
            isRunning && !wrappedUp,
            ageSec,
            file.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            toolText,
            lastText,
            subagents,
            checklist);
    }

    private static string ReadTailText(string path, int maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length <= 0) return string.Empty;
            var take = (int)Math.Min(maxBytes, fs.Length);
            if (fs.Length > take) fs.Seek(fs.Length - take, SeekOrigin.Begin);
            var buf = new byte[take];
            var read = fs.Read(buf, 0, take);
            return Encoding.UTF8.GetString(buf, 0, read);
        }
        catch { return string.Empty; }
    }

    private static string ExtractCustomTitle(string tail, string fullPath)
    {
        var matches = CustomTitleRx.Matches(tail);
        if (matches.Count > 0) return UnescapeJsonString(matches[^1].Groups[1].Value);

        var head = ReadHeadText(fullPath, 16_384);
        var m = CustomTitleRx.Match(head);
        return m.Success ? UnescapeJsonString(m.Groups[1].Value) : string.Empty;
    }

    private static string ReadHeadText(string path, int maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var take = (int)Math.Min(maxBytes, fs.Length);
            var buf = new byte[take];
            var read = fs.Read(buf, 0, take);
            return Encoding.UTF8.GetString(buf, 0, read);
        }
        catch { return string.Empty; }
    }

    private static List<ClaudePlanItem> ExtractChecklist(string tail)
    {
        var list = new List<ClaudePlanItem>();
        var matches = PlanArrayRx.Matches(tail);
        if (matches.Count == 0) return list;

        try
        {
            using var doc = JsonDocument.Parse(matches[^1].Groups[1].Value);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var item in doc.RootElement.EnumerateArray().Take(8))
            {
                if (!item.TryGetProperty("content", out var cProp)) continue;
                var content = (cProp.GetString() ?? "").Trim();
                if (string.IsNullOrEmpty(content)) continue;
                var status = item.TryGetProperty("status", out var sProp) ? (sProp.GetString() ?? "").Trim().ToLowerInvariant() : "pending";
                list.Add(new ClaudePlanItem(content, status));
            }
        }
        catch { /* ignore malformed tail snippet */ }
        return list;
    }

    private static (string LastText, string LastTool, string LastDetail, bool WrappedUp) ExtractRecentAssistantState(string tail)
    {
        var lines = tail.Split('\n');
        var start = Math.Max(0, lines.Length - 45);
        string lastText = "", lastTool = "", lastDetail = "";
        var wrappedUp = false;

        for (var i = start; i < lines.Length; i++)
        {
            var ln = lines[i].Trim();
            if (ln.Length == 0 || ln.Length > 65_536) continue;
            if (!ln.Contains("\"assistant\"", StringComparison.Ordinal)) continue;
            ParseAssistantLine(ln, ref lastText, ref lastTool, ref lastDetail, ref wrappedUp);
        }
        return (lastText, lastTool, lastDetail, wrappedUp);
    }

    private static void ParseAssistantLine(string ln, ref string lastText, ref string lastTool, ref string lastDetail, ref bool wrappedUp)
    {
        try
        {
            using var doc = JsonDocument.Parse(ln);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var tProp) || tProp.GetString() != "assistant") return;
            if (!root.TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var arr) || arr.ValueKind != JsonValueKind.Array) return;

            foreach (var c in arr.EnumerateArray())
            {
                var cType = c.TryGetProperty("type", out var ct) ? ct.GetString() : "";
                if (cType == "text" && c.TryGetProperty("text", out var txt))
                {
                    var norm = WhitespaceRx.Replace((txt.GetString() ?? "").Trim(), " ");
                    if (norm.Length > 0) lastText = norm.Length > 240 ? norm[..237] + "..." : norm;
                }
                else if (cType == "tool_use" && c.TryGetProperty("name", out var nm))
                {
                    ApplyToolUse(nm.GetString() ?? "", c, ref lastTool, ref lastDetail, ref wrappedUp);
                }
            }
        }
        catch { /* skip partial line */ }
    }

    private static void ApplyToolUse(string name, JsonElement c, ref string lastTool, ref string lastDetail, ref bool wrappedUp)
    {
        if (name == "mcp__ccd_turn__wrap_up")
        {
            wrappedUp = true; lastTool = "wrap_up"; lastDetail = "";
            return;
        }
        if (name is "mcp__ccd_turn__update_plan" or "TodoWrite") return;

        wrappedUp = false;
        lastTool = name;
        lastDetail = ExtractToolDetail(c);
    }

    private static string ExtractToolDetail(JsonElement c)
    {
        if (!c.TryGetProperty("input", out var inp) || inp.ValueKind != JsonValueKind.Object) return string.Empty;
        foreach (var key in new[] { "description", "command", "pattern", "file_path", "prompt" })
        {
            if (inp.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String)
            {
                var norm = WhitespaceRx.Replace((p.GetString() ?? "").Trim(), " ");
                if (norm.Length > 0) return norm.Length > 96 ? norm[..93] + "..." : norm;
            }
        }
        return string.Empty;
    }

    private static int CountActiveSubagents(string parentDir, string sessionId, DateTime nowUtc)
    {
        var subDir = Path.Combine(parentDir, sessionId, "subagents");
        if (!Directory.Exists(subDir)) return 0;
        var count = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(subDir, "agent-*.jsonl"))
            {
                if ((nowUtc - File.GetLastWriteTimeUtc(f)).TotalSeconds <= 900) count++;
            }
        }
        catch { /* ignore transient race */ }
        return count;
    }

    private static string UnescapeJsonString(string raw)
    {
        try { return JsonSerializer.Deserialize<string>($"\"{raw}\"") ?? raw; }
        catch { return raw; }
    }
}
