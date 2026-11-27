using System.Text;
using System.Text.Json;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record MergedSubagentNode(
    string Id,
    string Description,
    string AgentType,
    string Model,
    bool Finished,
    bool Running,
    int AgeSeconds,
    string Doing,
    string Owner,
    string Machine,
    bool IsRemote);

public sealed record MergedTreeNode(
    string SessionId,
    string CliSessionId,
    string Title,
    string ParentId,
    string Provider,
    string StatusCategory,
    string Status,
    bool Running,
    int AgeSeconds,
    string LastUtc,
    string Doing,
    string NeedsAction,
    string ActiveTool,
    string Owner,
    string Machine,
    bool IsRemote,
    IReadOnlyList<ClaudePlanItem> Checklist,
    IReadOnlyList<MergedSubagentNode> Subagents,
    IReadOnlyList<MergedTreeNode> Children);

public sealed record MergedSessionSummary(
    string Id,
    string Title,
    string Provider,
    string Status,
    bool Running,
    int AgeSeconds,
    string LastUtc,
    string ActiveTool,
    string Summary,
    int ActiveSubagents,
    string Owner,
    string Machine,
    bool IsRemote,
    IReadOnlyList<ClaudePlanItem> Checklist);

public sealed record RemotePeerInfo(
    string NodeId,
    string Owner,
    string MachineName,
    string HostTag,
    bool IsHost,
    bool Online,
    int AgeSeconds,
    string LastUtc,
    int TreeCount,
    int ActiveChats,
    IReadOnlyList<string> DetectedAgents);

public sealed class RemoteAgentReportRequest
{
    public string? Owner { get; set; }
    public string? MachineName { get; set; }
    public string? HostTag { get; set; }
    public List<string>? DetectedAgents { get; set; }
    public List<RemoteTreeInput>? Trees { get; set; }
    public List<RemoteSessionInput>? Sessions { get; set; }
}

public sealed class RemoteTreeInput
{
    public string? SessionId { get; set; }
    public string? CliSessionId { get; set; }
    public string? Title { get; set; }
    public string? ParentId { get; set; }
    public string? Provider { get; set; }
    public string? StatusCategory { get; set; }
    public string? Status { get; set; }
    public bool Running { get; set; }
    public int AgeSeconds { get; set; }
    public string? LastUtc { get; set; }
    public string? Doing { get; set; }
    public string? NeedsAction { get; set; }
    public string? ActiveTool { get; set; }
    public List<ClaudePlanItem>? Checklist { get; set; }
    public List<RemoteSubagentInput>? Subagents { get; set; }
    public List<RemoteTreeInput>? Children { get; set; }
}

public sealed class RemoteSubagentInput
{
    public string? Id { get; set; }
    public string? Description { get; set; }
    public string? AgentType { get; set; }
    public string? Model { get; set; }
    public bool Finished { get; set; }
    public bool Running { get; set; }
    public int AgeSeconds { get; set; }
    public string? Doing { get; set; }
}

public sealed class RemoteSessionInput
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Provider { get; set; }
    public string? Status { get; set; }
    public bool Running { get; set; }
    public int AgeSeconds { get; set; }
    public string? LastUtc { get; set; }
    public string? ActiveTool { get; set; }
    public string? Summary { get; set; }
    public int ActiveSubagents { get; set; }
    public List<ClaudePlanItem>? Checklist { get; set; }
}

public sealed class RemoteAgentRegistryService
{
    private const int OnlineWindowSec = 90;
    private const int ExpireWindowSec = 6 * 3600;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly HubOptions _options;
    private readonly object _sync = new();
    private readonly Dictionary<string, StoredRemotePeer> _peers = new(StringComparer.OrdinalIgnoreCase);

    public RemoteAgentRegistryService(HubOptions options)
    {
        _options = options;
        LoadFromDisk();
    }

    private string StorePath => Path.Combine(_options.HubDataDir, "remote-agents.json");

    public string HostOwner =>
        string.IsNullOrWhiteSpace(_options.Config.HostDisplayName)
            ? (string.IsNullOrWhiteSpace(Environment.UserName) ? "Host" : Environment.UserName)
            : _options.Config.HostDisplayName.Trim();

    public string HostMachine => Environment.MachineName;

    public (string NodeId, int TreeCount, int SessionCount) UpsertReport(
        RemoteAgentReportRequest req,
        string fallbackOwner,
        string remoteIp)
    {
        var owner = HubAuthService.SanitizeDisplayName(string.IsNullOrWhiteSpace(req.Owner) ? fallbackOwner : req.Owner);
        var machine = SanitizeMachine(string.IsNullOrWhiteSpace(req.MachineName) ? remoteIp : req.MachineName);
        var hostTag = SanitizeShort(req.HostTag, 24, "remote");
        var nodeId = MakeNodeId(owner, machine);
        var nowUtc = DateTime.UtcNow;

        var agents = (req.DetectedAgents ?? [])
            .Select(a => SanitizeShort(a, 24, ""))
            .Where(a => !string.IsNullOrEmpty(a))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        var trees = (req.Trees ?? [])
            .Take(10)
            .Select((t, i) => NormalizeTree(t, nodeId, owner, machine, depth: 0, fallbackIdx: i))
            .ToList();

        var sessions = (req.Sessions ?? [])
            .Take(16)
            .Select((s, i) => NormalizeSession(s, nodeId, owner, machine, i))
            .ToList();

        lock (_sync)
        {
            _peers[nodeId] = new StoredRemotePeer(nodeId, owner, machine, hostTag, nowUtc, agents, trees, sessions);
            PruneExpiredLocked(nowUtc);
            SaveLocked();
        }
        return (nodeId, trees.Count, sessions.Count);
    }

    public bool RemovePeer(string nodeId)
    {
        if (string.IsNullOrWhiteSpace(nodeId)) return false;
        lock (_sync)
        {
            var ok = _peers.Remove(nodeId.Trim());
            if (ok) SaveLocked();
            return ok;
        }
    }

    public IReadOnlyList<RemotePeerInfo> GetPeers(int localTreeCount, int localActiveChats)
    {
        var now = DateTime.UtcNow;
        var list = new List<RemotePeerInfo>
        {
            new(
                NodeId: MakeNodeId(HostOwner, HostMachine),
                Owner: HostOwner,
                MachineName: HostMachine,
                HostTag: "host",
                IsHost: true,
                Online: true,
                AgeSeconds: 0,
                LastUtc: now.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                TreeCount: localTreeCount,
                ActiveChats: localActiveChats,
                DetectedAgents: ["Claude", "Antigravity"])
        };

        lock (_sync)
        {
            PruneExpiredLocked(now);
            foreach (var p in _peers.Values.OrderByDescending(x => x.UpdatedUtc))
            {
                var age = Math.Max(0, (int)Math.Round((now - p.UpdatedUtc).TotalSeconds));
                var active = p.Trees.Sum(CountRunning) + p.Sessions.Count(s => s.Running);
                list.Add(new RemotePeerInfo(
                    p.NodeId, p.Owner, p.MachineName, p.HostTag,
                    IsHost: false,
                    Online: age <= OnlineWindowSec,
                    AgeSeconds: age,
                    LastUtc: p.UpdatedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    TreeCount: p.Trees.Count,
                    ActiveChats: active,
                    DetectedAgents: p.DetectedAgents));
            }
        }
        return list;
    }

    public IReadOnlyList<MergedTreeNode> BuildMergedTrees(IReadOnlyList<ClaudeTreeNode> localTrees)
    {
        var now = DateTime.UtcNow;
        var result = new List<MergedTreeNode>(localTrees.Count + 8);
        foreach (var t in localTrees)
            result.Add(WrapLocalTree(t, HostOwner, HostMachine));

        lock (_sync)
        {
            PruneExpiredLocked(now);
            foreach (var p in _peers.Values.OrderByDescending(x => x.UpdatedUtc))
            {
                var drift = Math.Max(0, (int)Math.Round((now - p.UpdatedUtc).TotalSeconds));
                var isStale = drift > OnlineWindowSec;
                foreach (var t in p.Trees)
                    result.Add(ApplyAgeDrift(t, drift, isStale));
            }
        }
        return result;
    }

    public IReadOnlyList<MergedSessionSummary> BuildMergedSessions(IReadOnlyList<ClaudeSessionSummary> localSessions)
    {
        var now = DateTime.UtcNow;
        var result = new List<MergedSessionSummary>(localSessions.Count + 8);
        foreach (var s in localSessions)
        {
            result.Add(new MergedSessionSummary(
                s.Id, s.Title, "claude", s.Status, s.Running, s.AgeSeconds, s.LastUtc,
                s.ActiveTool, s.Summary, s.ActiveSubagents, HostOwner, HostMachine, IsRemote: false, s.Checklist));
        }

        lock (_sync)
        {
            PruneExpiredLocked(now);
            foreach (var p in _peers.Values.OrderByDescending(x => x.UpdatedUtc))
            {
                var drift = Math.Max(0, (int)Math.Round((now - p.UpdatedUtc).TotalSeconds));
                var isStale = drift > OnlineWindowSec;
                foreach (var s in p.Sessions)
                {
                    result.Add(s with
                    {
                        AgeSeconds = s.AgeSeconds + drift,
                        Running = !isStale && s.Running,
                        Status = isStale && s.Running ? "Offline" : s.Status
                    });
                }
            }
        }
        return result;
    }

    private static MergedTreeNode WrapLocalTree(ClaudeTreeNode n, string owner, string machine) =>
        new(
            n.SessionId, n.CliSessionId, n.Title, n.ParentId, "claude",
            n.StatusCategory, n.Status, n.Running, n.AgeSeconds, n.LastUtc,
            n.Doing, n.NeedsAction, n.ActiveTool, owner, machine, IsRemote: false,
            n.Checklist,
            n.Subagents.Select(s => new MergedSubagentNode(
                s.Id, s.Description, s.AgentType, s.Model, s.Finished, s.Running, s.AgeSeconds, s.Doing,
                owner, machine, IsRemote: false)).ToList(),
            n.Children.Select(c => WrapLocalTree(c, owner, machine)).ToList());

    private static MergedTreeNode NormalizeTree(RemoteTreeInput t, string nodeId, string owner, string machine, int depth, int fallbackIdx)
    {
        var rawId = string.IsNullOrWhiteSpace(t.SessionId) ? $"t{depth}_{fallbackIdx}" : t.SessionId.Trim();
        var sid = $"remote:{nodeId}:{rawId}";
        var provider = SanitizeProvider(t.Provider);
        var subs = (t.Subagents ?? []).Take(4).Select((s, i) => new MergedSubagentNode(
            Id: SanitizeShort(s.Id, 64, $"sa_{i}"),
            Description: SanitizeShort(s.Description, 140, "Subagent"),
            AgentType: SanitizeShort(s.AgentType, 32, "agent"),
            Model: SanitizeShort(s.Model, 32, ""),
            Finished: s.Finished,
            Running: s.Running,
            AgeSeconds: Math.Max(0, s.AgeSeconds),
            Doing: SanitizeShort(s.Doing, 180, ""),
            Owner: owner,
            Machine: machine,
            IsRemote: true)).ToList();

        var kids = depth >= 2
            ? new List<MergedTreeNode>()
            : (t.Children ?? []).Take(24).Select((c, i) => NormalizeTree(c, nodeId, owner, machine, depth + 1, i)).ToList();

        var checks = (t.Checklist ?? []).Take(8)
            .Where(c => !string.IsNullOrWhiteSpace(c.Content))
            .Select(c => new ClaudePlanItem(SanitizeShort(c.Content, 140, ""), SanitizeShort(c.Status, 24, "pending")))
            .ToList();

        return new MergedTreeNode(
            SessionId: sid,
            CliSessionId: SanitizeShort(t.CliSessionId, 64, ""),
            Title: SanitizeShort(t.Title, 140, $"{owner} {provider} chat"),
            ParentId: string.IsNullOrWhiteSpace(t.ParentId) ? "" : $"remote:{nodeId}:{t.ParentId.Trim()}",
            Provider: provider,
            StatusCategory: SanitizeShort(t.StatusCategory, 24, t.Running ? "in_progress" : "idle"),
            Status: SanitizeShort(t.Status, 24, t.Running ? "Running" : "Idle"),
            Running: t.Running,
            AgeSeconds: Math.Max(0, t.AgeSeconds),
            LastUtc: SanitizeShort(t.LastUtc, 32, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")),
            Doing: SanitizeShort(t.Doing, 260, ""),
            NeedsAction: SanitizeShort(t.NeedsAction, 160, ""),
            ActiveTool: SanitizeShort(t.ActiveTool, 96, ""),
            Owner: owner,
            Machine: machine,
            IsRemote: true,
            Checklist: checks,
            Subagents: subs,
            Children: kids);
    }

    private static MergedSessionSummary NormalizeSession(RemoteSessionInput s, string nodeId, string owner, string machine, int idx) =>
        new(
            Id: $"remote:{nodeId}:{(string.IsNullOrWhiteSpace(s.Id) ? $"s{idx}" : s.Id.Trim())}",
            Title: SanitizeShort(s.Title, 120, $"{owner} chat"),
            Provider: SanitizeProvider(s.Provider),
            Status: SanitizeShort(s.Status, 24, s.Running ? "Running" : "Idle"),
            Running: s.Running,
            AgeSeconds: Math.Max(0, s.AgeSeconds),
            LastUtc: SanitizeShort(s.LastUtc, 32, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")),
            ActiveTool: SanitizeShort(s.ActiveTool, 96, ""),
            Summary: SanitizeShort(s.Summary, 240, ""),
            ActiveSubagents: Math.Clamp(s.ActiveSubagents, 0, 16),
            Owner: owner,
            Machine: machine,
            IsRemote: true,
            Checklist: (s.Checklist ?? []).Take(8).ToList());

    private static MergedTreeNode ApplyAgeDrift(MergedTreeNode n, int drift, bool isStale) =>
        n with
        {
            AgeSeconds = n.AgeSeconds + drift,
            Running = !isStale && n.Running,
            Status = isStale && n.Running ? "Offline" : n.Status,
            Subagents = n.Subagents.Select(s => s with { AgeSeconds = s.AgeSeconds + drift, Running = !isStale && s.Running }).ToList(),
            Children = n.Children.Select(c => ApplyAgeDrift(c, drift, isStale)).ToList()
        };

    private static int CountRunning(MergedTreeNode n) =>
        (n.Running ? 1 : 0) + n.Children.Sum(CountRunning);

    private void PruneExpiredLocked(DateTime now)
    {
        var stale = _peers.Where(kv => (now - kv.Value.UpdatedUtc).TotalSeconds > ExpireWindowSec).Select(kv => kv.Key).ToList();
        foreach (var k in stale) _peers.Remove(k);
    }

    private void LoadFromDisk()
    {
        try
        {
            if (!File.Exists(StorePath)) return;
            var items = JsonSerializer.Deserialize<List<StoredRemotePeer>>(File.ReadAllText(StorePath, Encoding.UTF8), JsonOpts);
            if (items is null) return;
            var now = DateTime.UtcNow;
            foreach (var p in items)
            {
                if (!string.IsNullOrWhiteSpace(p.NodeId) && (now - p.UpdatedUtc).TotalSeconds <= ExpireWindowSec)
                    _peers[p.NodeId] = p;
            }
        }
        catch { /* ignore corrupt cache */ }
    }

    private void SaveLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(_peers.Values.ToList(), JsonOpts) + "\n", new UTF8Encoding(false));
        }
        catch { /* non-fatal */ }
    }

    private static string MakeNodeId(string owner, string machine) =>
        $"{owner.ToLowerInvariant().Replace(' ', '-')}-{machine.ToLowerInvariant()}";

    private static string SanitizeMachine(string raw)
    {
        var sb = new StringBuilder(32);
        foreach (var ch in (raw ?? "").Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.') sb.Append(ch);
            if (sb.Length >= 32) break;
        }
        return sb.Length > 0 ? sb.ToString() : "remote-pc";
    }

    private static string SanitizeProvider(string? raw) =>
        (raw ?? "claude").Trim().ToLowerInvariant() switch
        {
            "antigravity" or "agy" or "gemini" => "antigravity",
            "codex" or "openai" => "codex",
            "deepseek" => "deepseek",
            "unity" => "unity",
            "blender" => "blender",
            _ => "claude"
        };

    private static string SanitizeShort(string? raw, int maxLen, string fallback)
    {
        var s = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(s)) return fallback;
        return s.Length <= maxLen ? s : s[..(maxLen - 3)] + "...";
    }

    private sealed record StoredRemotePeer(
        string NodeId,
        string Owner,
        string MachineName,
        string HostTag,
        DateTime UpdatedUtc,
        List<string> DetectedAgents,
        List<MergedTreeNode> Trees,
        List<MergedSessionSummary> Sessions);
}
