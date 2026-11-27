// ClaudeSessionReaderService.Tree.cs - Builds the Claude Desktop Lead Chat -> Sub-chat -> Subagent family tree.
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

public sealed record ClaudeSubagentNode(
    string Id,
    string Description,
    string AgentType,
    string Model,
    bool Finished,
    bool Running,
    int AgeSeconds,
    string Doing);

public sealed record ClaudeTreeNode(
    string SessionId,
    string CliSessionId,
    string Title,
    string ParentId,
    string StatusCategory,
    string Status,
    bool Running,
    int AgeSeconds,
    string LastUtc,
    string Doing,
    string NeedsAction,
    string ActiveTool,
    IReadOnlyList<ClaudePlanItem> Checklist,
    IReadOnlyList<ClaudeSubagentNode> Subagents,
    IReadOnlyList<ClaudeTreeNode> Children);

public sealed partial class ClaudeSessionReaderService
{
    private IReadOnlyList<ClaudeTreeNode>? _treeCache;
    private DateTime _treeCacheUtc = DateTime.MinValue;

    public IReadOnlyList<ClaudeTreeNode> GetSessionTrees(int maxRoots = 12, int cacheSeconds = 5)
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            if (_treeCache is not null && (now - _treeCacheUtc).TotalSeconds < cacheSeconds)
                return _treeCache;
        }

        var desktopDir = ResolveDesktopSessionsDir();
        if (string.IsNullOrEmpty(desktopDir) || !Directory.Exists(desktopDir))
            return Array.Empty<ClaudeTreeNode>();

        var liveByCli = BuildLiveLookup(now);
        var raw = ReadDesktopSessions(desktopDir, now, filterRepo: string.IsNullOrEmpty(DesktopSessionsDirectory));
        var byId = raw.ToDictionary(r => r.SessionId, StringComparer.OrdinalIgnoreCase);

        var childrenByParent = new Dictionary<string, List<RawDesktopSession>>(StringComparer.OrdinalIgnoreCase);
        var roots = new List<RawDesktopSession>();
        foreach (var item in raw)
        {
            if (!string.IsNullOrEmpty(item.ParentId) && !item.Detached && byId.ContainsKey(item.ParentId))
            {
                if (!childrenByParent.TryGetValue(item.ParentId, out var list))
                    childrenByParent[item.ParentId] = list = new List<RawDesktopSession>();
                list.Add(item);
            }
            else
            {
                roots.Add(item);
            }
        }

        // Deduplicate repeating scheduled tasks with identical titles (keep newest) and prioritize trees with children.
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orderedRoots = roots
            .OrderByDescending(r => childrenByParent.ContainsKey(r.SessionId) ? 1 : 0)
            .ThenByDescending(r => r.LastActivityMs)
            .Where(r =>
            {
                var hasKids = childrenByParent.ContainsKey(r.SessionId);
                if (!hasKids && r.AgeSeconds > 86_400) return false;
                if (!hasKids && !seenTitles.Add(r.Title)) return false;
                return true;
            })
            .Take(maxRoots)
            .ToList();

        var built = orderedRoots.Select(r => BuildNode(r, childrenByParent, liveByCli, now, depth: 0)).ToList();

        lock (_sync)
        {
            _treeCache = built;
            _treeCacheUtc = now;
        }
        return built;
    }

    private ClaudeTreeNode BuildNode(
        RawDesktopSession r,
        Dictionary<string, List<RawDesktopSession>> childrenMap,
        Dictionary<string, ClaudeSessionSummary> liveByCli,
        DateTime nowUtc,
        int depth)
    {
        liveByCli.TryGetValue(r.CliSessionId, out var live);
        var subs = ReadSubagents(r.CliSessionId, nowUtc, maxSubs: depth == 0 ? 4 : 3);
        var activeSub = subs.Any(s => s.Running);

        var running = (live is not null && live.Running) || activeSub;
        var statusCat = !string.IsNullOrEmpty(r.StatusCategory)
            ? r.StatusCategory
            : (running ? "in_progress" : "idle");
        var status = running ? "Running"
            : statusCat == "blocked" ? "Blocked"
            : statusCat == "review_ready" ? "Review ready"
            : statusCat == "completed" ? "Completed"
            : (live?.Status ?? "Idle");

        var doing = !string.IsNullOrEmpty(r.StatusDetail)
            ? r.StatusDetail
            : (live is not null && !string.IsNullOrEmpty(live.Summary) ? live.Summary : (live?.ActiveTool ?? ""));
        var activeTool = live?.ActiveTool ?? "";
        var checklist = live?.Checklist ?? Array.Empty<ClaudePlanItem>();

        var kids = new List<ClaudeTreeNode>();
        if (depth < 3 && childrenMap.TryGetValue(r.SessionId, out var rawKids))
        {
            var sorted = rawKids
                .OrderByDescending(k => liveByCli.TryGetValue(k.CliSessionId, out var lk) && lk.Running ? 1 : 0)
                .ThenByDescending(k => k.StatusCategory is "blocked" or "review_ready" ? 1 : 0)
                .ThenByDescending(k => k.LastActivityMs);
            foreach (var k in sorted)
                kids.Add(BuildNode(k, childrenMap, liveByCli, nowUtc, depth + 1));
        }

        return new ClaudeTreeNode(
            r.SessionId,
            r.CliSessionId,
            r.Title,
            r.Detached ? "" : r.ParentId,
            statusCat,
            status,
            running,
            r.AgeSeconds,
            r.LastUtc,
            doing,
            r.NeedsAction,
            activeTool,
            checklist,
            subs,
            kids);
    }

    private Dictionary<string, ClaudeSessionSummary> BuildLiveLookup(DateTime nowUtc)
    {
        var map = new Dictionary<string, ClaudeSessionSummary>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(SessionsDirectory)) return map;
        var cutoff = nowUtc.AddHours(-3);
        var files = new DirectoryInfo(SessionsDirectory)
            .EnumerateFiles("*.jsonl", SearchOption.TopDirectoryOnly)
            .Where(f => f.LastWriteTimeUtc >= cutoff)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(24);
        foreach (var f in files)
        {
            var s = SummarizeSessionFile(f, nowUtc);
            if (s is not null) map[s.Id] = s;
        }
        return map;
    }

    private List<ClaudeSubagentNode> ReadSubagents(string cliSessionId, DateTime nowUtc, int maxSubs)
    {
        var list = new List<ClaudeSubagentNode>();
        if (string.IsNullOrEmpty(cliSessionId) || !Directory.Exists(SessionsDirectory)) return list;
        var subDir = Path.Combine(SessionsDirectory, cliSessionId, "subagents");
        if (!Directory.Exists(subDir)) return list;

        try
        {
            var metas = new DirectoryInfo(subDir)
                .EnumerateFiles("agent-*.meta.json", SearchOption.TopDirectoryOnly)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(maxSubs)
                .ToList();

            foreach (var mf in metas)
            {
                var sub = ParseSubagentMeta(mf, nowUtc);
                if (sub is not null) list.Add(sub);
            }
        }
        catch { /* transient race */ }
        return list;
    }

    private static ClaudeSubagentNode? ParseSubagentMeta(FileInfo metaFile, DateTime nowUtc)
    {
        try
        {
            var text = ReadHeadText(metaFile.FullName, 8_192);
            if (string.IsNullOrWhiteSpace(text)) return null;
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var id = metaFile.Name.Replace(".meta.json", "", StringComparison.OrdinalIgnoreCase);
            var desc = GetStr(root, "description");
            if (string.IsNullOrWhiteSpace(desc)) desc = id;
            var agentType = GetStr(root, "agentType");
            if (string.IsNullOrWhiteSpace(agentType)) agentType = "agent";
            var model = GetStr(root, "model");
            var finished = root.TryGetProperty("finished", out var fp) && fp.ValueKind == JsonValueKind.True;

            var jsonlPath = metaFile.FullName.Replace(".meta.json", ".jsonl", StringComparison.OrdinalIgnoreCase);
            var refTime = File.Exists(jsonlPath) ? File.GetLastWriteTimeUtc(jsonlPath) : metaFile.LastWriteTimeUtc;
            var ageSec = Math.Max(0, (int)Math.Round((nowUtc - refTime).TotalSeconds));
            var running = !finished && ageSec <= 1800;

            var doing = "";
            if (File.Exists(jsonlPath))
            {
                var tail = ReadTailText(jsonlPath, 24_576);
                var (lastText, lastTool, lastDetail, _) = ExtractRecentAssistantState(tail);
                doing = !string.IsNullOrEmpty(lastDetail) ? $"{lastTool}: {lastDetail}"
                    : (!string.IsNullOrEmpty(lastText) ? lastText : lastTool);
                if (doing.Length > 140) doing = doing[..137] + "...";
            }

            return new ClaudeSubagentNode(id, desc, agentType, model, finished, running, ageSec, doing);
        }
        catch { return null; }
    }

    private List<RawDesktopSession> ReadDesktopSessions(string dir, DateTime nowUtc, bool filterRepo)
    {
        var list = new List<RawDesktopSession>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "local_*.json", SearchOption.TopDirectoryOnly))
            {
                var rec = ParseDesktopSessionFile(f, nowUtc, filterRepo);
                if (rec is not null) list.Add(rec);
            }
        }
        catch { /* ignore transient fs errors */ }
        return list;
    }

    private static RawDesktopSession? ParseDesktopSessionFile(string path, DateTime nowUtc, bool filterRepo)
    {
        try
        {
            var raw = ReadHeadText(path, 256_000);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.TryGetProperty("isArchived", out var arch) && arch.ValueKind == JsonValueKind.True) return null;

            var cwd = GetStr(root, "cwd");
            if (filterRepo && !cwd.Contains("Zombera", StringComparison.OrdinalIgnoreCase)) return null;

            var sessionId = GetStr(root, "sessionId");
            if (string.IsNullOrEmpty(sessionId)) return null;
            var cliId = GetStr(root, "cliSessionId");
            var title = GetStr(root, "title");
            if (string.IsNullOrWhiteSpace(title))
                title = !string.IsNullOrEmpty(cliId) && cliId.Length >= 8 ? $"Claude {cliId[..8]}" : sessionId;

            var detached = root.TryGetProperty("lineageDetached", out var det) && det.ValueKind == JsonValueKind.True;
            var parentId = "";
            if (root.TryGetProperty("spawnedFrom", out var sf) && sf.ValueKind == JsonValueKind.Object)
                parentId = GetStr(sf, "sessionId");

            var actMs = root.TryGetProperty("lastActivityAt", out var am) && am.TryGetInt64(out var msv) ? msv : 0L;
            var lastUtcDt = actMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(actMs).UtcDateTime : File.GetLastWriteTimeUtc(path);
            var ageSec = Math.Max(0, (int)Math.Round((nowUtc - lastUtcDt).TotalSeconds));

            string cat = "", detail = "", needs = "";
            if (root.TryGetProperty("postTurnSummary", out var pts) && pts.ValueKind == JsonValueKind.Object)
            {
                cat = GetStr(pts, "status_category");
                detail = GetStr(pts, "status_detail");
                needs = GetStr(pts, "needs_action");
            }

            return new RawDesktopSession(
                sessionId, cliId, title, parentId, detached, actMs,
                lastUtcDt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ageSec, cat, detail, needs);
        }
        catch { return null; }
    }

    private string? ResolveDesktopSessionsDir()
    {
        if (!string.IsNullOrWhiteSpace(DesktopSessionsDirectory)) return DesktopSessionsDirectory;
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var claudeData = Path.Combine(localApp, "Claude-Data");
        if (!Directory.Exists(claudeData)) return null;

        string? bestDir = null;
        var bestTime = DateTime.MinValue;
        try
        {
            foreach (var profile in Directory.EnumerateDirectories(claudeData, "claude_*"))
            {
                var ccs = Path.Combine(profile, "claude-code-sessions");
                if (!Directory.Exists(ccs)) continue;
                foreach (var org in Directory.EnumerateDirectories(ccs))
                {
                    foreach (var acct in Directory.EnumerateDirectories(org))
                    {
                        var wt = Directory.GetLastWriteTimeUtc(acct);
                        if (wt > bestTime && Directory.EnumerateFiles(acct, "local_*.json").Any())
                        {
                            bestTime = wt;
                            bestDir = acct;
                        }
                    }
                }
            }
        }
        catch { /* ignore access issues */ }
        return bestDir;
    }

    private static string GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    private sealed record RawDesktopSession(
        string SessionId,
        string CliSessionId,
        string Title,
        string ParentId,
        bool Detached,
        long LastActivityMs,
        string LastUtc,
        int AgeSeconds,
        string StatusCategory,
        string StatusDetail,
        string NeedsAction);
}
