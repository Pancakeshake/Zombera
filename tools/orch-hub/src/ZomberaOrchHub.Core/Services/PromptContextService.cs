using System.Text.RegularExpressions;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record PromptStagedImageDto(
    string? Path,
    string? Label,
    string[]? Notes);

public sealed record PromptContextRequest(
    string? SystemId,
    string? CycleId,
    string? Task,
    bool ForceRefresh = true,
    PromptStagedImageDto[]? StagedImages = null);

public sealed record PromptSendRequest(
    string? TargetId,
    string? Prompt);

public sealed record PromptFileLinkDto(
    string Path,
    string Reason,
    bool Exists);

public sealed record PromptConflictDto(
    string Kind,
    string Severity,
    string System,
    string Detail);

public sealed record PromptAiTargetDto(
    string Id,
    string Label,
    string Provider,
    string Kind,
    string Destination,
    string Reason);

public sealed record PromptSecondarySystemDto(
    string SystemId,
    string SystemLabel,
    string CycleId,
    string CycleName,
    string[] Files,
    string[] Guardrails);

public sealed record PromptContextResultDto(
    bool Ok,
    string DetectedUtc,
    string SystemId,
    string SystemLabel,
    string CycleId,
    string CycleName,
    string Confidence,
    int ConfidenceScore,
    string? LowConfidenceReason,
    PromptSecondarySystemDto[] SecondarySystems,
    string RecommendedTargetId,
    string RecommendedReason,
    PromptAiTargetDto[] Targets,
    PromptFileLinkDto[] Files,
    string[] DependsOn,
    string[] DependedOnBy,
    PromptConflictDto[] Conflicts,
    string[] Guardrails,
    string EntryCommand,
    string LoopSummary,
    string PromptMarkdown,
    int EstimatedTokens);

/// <summary>
/// Builds concise, high-signal AI context prompts from Zombera's 9 Game Systems &amp; 17 Development Cycles:
/// weighted phrase auto-detection with negation stripping, low-confidence gating, cross-system secondary context,
/// verified on-disk files, dependencies, live active-chat conflicts, and recommended direct AI dispatch target.
/// Read-only; never touches Assets/ or Unity.
/// </summary>
public sealed partial class PromptContextService
{
    public const string GameSimConversationId = "4f064e0e-8d5e-4ae4-911c-e85c17b4a2d1";

    private readonly HubOptions _options;
    private readonly DevCycleMetricsService _cycles;
    private readonly ClaudeSessionReaderService _claude;
    private readonly object _idxLock = new();
    private string[] _repoFileIndex = [];
    private DateTime _idxBuiltUtc = DateTime.MinValue;

    public PromptContextService(HubOptions options, DevCycleMetricsService cycles, ClaudeSessionReaderService claude)
    {
        _options = options;
        _cycles = cycles;
        _claude = claude;
    }

    public object GetCatalog()
    {
        var snap = _cycles.GetSnapshot(forceRefresh: true);
        return new
        {
            ok = true,
            systems = snap.Systems,
            cycles = snap.Cycles,
            targets = BuildTargets()
        };
    }

    public PromptContextResultDto BuildContext(PromptContextRequest? req)
    {
        req ??= new PromptContextRequest(null, null, null, ForceRefresh: true);
        var snap = _cycles.GetSnapshot(forceRefresh: req.ForceRefresh);
        var task = (req.Task ?? "").Trim();
        var targets = BuildTargets();

        var resolved = ResolveSystemAndCycle(snap, req.SystemId, req.CycleId, task);
        if (resolved.Confidence == "low")
        {
            var reason = "Task is too vague to auto-detect a Game System reliably. Pick a Game System above or mention the specific system/file.";
            var lowMd = RenderLowConfidenceMarkdown(task, snap, reason);
            return new PromptContextResultDto(
                Ok: true,
                DetectedUtc: DateTime.UtcNow.ToString("HH:mm:ss"),
                SystemId: "",
                SystemLabel: "Needs System Selection",
                CycleId: "",
                CycleName: "",
                Confidence: "low",
                ConfidenceScore: resolved.Score,
                LowConfidenceReason: reason,
                SecondarySystems: [],
                RecommendedTargetId: "clipboard",
                RecommendedReason: reason,
                Targets: targets,
                Files: [],
                DependsOn: [],
                DependedOnBy: [],
                Conflicts: [],
                Guardrails: [],
                EntryCommand: "",
                LoopSummary: "",
                PromptMarkdown: lowMd,
                EstimatedTokens: Math.Max(1, (int)Math.Ceiling(lowMd.Length / 4.0)));
        }

        var sys = resolved.Sys;
        var cyc = resolved.Cyc;
        var meta = GetSystemMeta(sys.Id);
        var files = BuildRelevantFiles(sys, cyc, meta, task);
        var secondary = BuildSecondarySystems(snap, resolved.SecondaryHits);
        var conflicts = BuildConflicts(sys, cyc, meta, secondary);
        var (recId, recReason) = ResolveRecommendedTarget(sys, cyc, meta, task);

        var loopSummary = cyc is not null
            ? $"{cyc.Name} ({cyc.Env}) · Avg loop {cyc.LoopSpeedText}" +
              (cyc.Measured ? $" (measured, {cyc.SampleCount} runs)" : " (baseline)") +
              (string.IsNullOrWhiteSpace(cyc.LastStatus) ? "" : $" · {cyc.LastStatus}")
            : sys.Label;

        var guardrails = cyc is not null && cyc.NeverDo.Length > 0
            ? cyc.NeverDo
            : ["Keep files under 500 lines and cognitive complexity under 15.", "Never run git commit/stash/reset/checkout in A:\\Zombera."];

        var md = RenderMarkdown(task, sys, cyc, files, meta.DependsOn, meta.DependedOnBy, conflicts, guardrails, loopSummary, secondary, req.StagedImages);
        var estTokens = Math.Max(1, (int)Math.Ceiling(md.Length / 4.0));

        return new PromptContextResultDto(
            Ok: true,
            DetectedUtc: DateTime.UtcNow.ToString("HH:mm:ss"),
            SystemId: sys.Id,
            SystemLabel: sys.Label,
            CycleId: cyc?.Id ?? "",
            CycleName: cyc?.Name ?? "",
            Confidence: resolved.Confidence,
            ConfidenceScore: resolved.Score,
            LowConfidenceReason: null,
            SecondarySystems: secondary,
            RecommendedTargetId: recId,
            RecommendedReason: recReason,
            Targets: targets,
            Files: files,
            DependsOn: meta.DependsOn,
            DependedOnBy: meta.DependedOnBy,
            Conflicts: conflicts,
            Guardrails: guardrails,
            EntryCommand: cyc?.EntryCommand ?? "",
            LoopSummary: loopSummary,
            PromptMarkdown: md,
            EstimatedTokens: estTokens);
    }

    public PromptAiTargetDto[] BuildTargets() =>
    [
        new("antigravity:orch-lab", "Antigravity · Orch Lab", "antigravity", "antigravity",
            AntigravityChatBridgeService.DefaultConversationId, "Grand Orchestrator Hub, Workflow Playground & UI tooling"),
        new("antigravity:game-sim", "Antigravity · Game Sim", "antigravity", "antigravity",
            GameSimConversationId, "3D/2D Game Sim, Road QA, RTS/Combat & shared SimCore parity"),
        new("thread:grandplan", "Claude / Fleet · grandplan", "claude", "thread",
            "grandplan", "Main orchestration thread for World Builder, Unity & Blender workers"),
        new("clipboard", "Clipboard Only (Claude / Codex / Any AI)", "codex", "clipboard",
            "", "Copy exact context pack to paste into Claude Desktop or Codex")
    ];

    private sealed record ScoredHit(string SystemId, string? CycleId, int Score);
    private sealed record ResolveResult(GameSystemDefDto Sys, DevCycleDto? Cyc, string Confidence, int Score, ScoredHit[] SecondaryHits);

    private static ResolveResult ResolveSystemAndCycle(
        DevCyclesPayloadDto snap, string? rawSysId, string? rawCycleId, string task)
    {
        var explicitSys = !string.IsNullOrWhiteSpace(rawSysId)
            && !rawSysId.Equals("all", StringComparison.OrdinalIgnoreCase)
            && !rawSysId.Equals("auto", StringComparison.OrdinalIgnoreCase);
        var explicitCyc = !string.IsNullOrWhiteSpace(rawCycleId)
            && !rawCycleId.Equals("all", StringComparison.OrdinalIgnoreCase)
            && !rawCycleId.Equals("auto", StringComparison.OrdinalIgnoreCase);

        var cleanedTask = StripNegatedClauses(task);
        var allHits = ScoreAllSystems(snap, cleanedTask);

        if (explicitCyc)
        {
            var c = snap.Cycles.FirstOrDefault(x => x.Id.Equals(rawCycleId, StringComparison.OrdinalIgnoreCase));
            if (c is not null)
            {
                var s = snap.Systems.FirstOrDefault(x => x.Id.Equals(c.SystemId, StringComparison.OrdinalIgnoreCase)) ?? snap.Systems[0];
                var sec = allHits.Where(h => !h.SystemId.Equals(s.Id, StringComparison.OrdinalIgnoreCase) && h.Score >= 85).Take(1).ToArray();
                return new(s, c, "manual", 100, sec);
            }
        }

        if (explicitSys)
        {
            var s = snap.Systems.FirstOrDefault(x => x.Id.Equals(rawSysId, StringComparison.OrdinalIgnoreCase));
            if (s is not null)
            {
                var c = PickBestCycleForTask(snap.Cycles.Where(x => x.SystemId == s.Id).ToArray(), cleanedTask)
                    ?? snap.Cycles.FirstOrDefault(x => x.SystemId == s.Id);
                var sec = allHits.Where(h => !h.SystemId.Equals(s.Id, StringComparison.OrdinalIgnoreCase) && h.Score >= 85).Take(1).ToArray();
                return new(s, c, "manual", 100, sec);
            }
        }

        if (allHits.Length > 0 && allHits[0].Score >= 30)
        {
            var top = allHits[0];
            var s = snap.Systems.FirstOrDefault(x => x.Id == top.SystemId) ?? snap.Systems[0];
            var c = !string.IsNullOrWhiteSpace(top.CycleId)
                ? snap.Cycles.FirstOrDefault(x => x.Id == top.CycleId)
                : snap.Cycles.FirstOrDefault(x => x.SystemId == s.Id);
            var conf = top.Score >= 85 ? "high" : "medium";
            var sec = allHits.Skip(1).Where(h => !h.SystemId.Equals(s.Id, StringComparison.OrdinalIgnoreCase) && h.Score >= 85).Take(1).ToArray();
            return new(s, c, conf, top.Score, sec);
        }

        // Low-confidence gate: never silently dump vague prompts into World Gen
        var fallback = snap.Systems[0];
        return new(fallback, snap.Cycles.FirstOrDefault(x => x.SystemId == fallback.Id), "low", allHits.Length > 0 ? allHits[0].Score : 0, []);
    }

    private static ScoredHit[] ScoreAllSystems(DevCyclesPayloadDto snap, string cleanedTask)
    {
        if (string.IsNullOrWhiteSpace(cleanedTask)) return [];
        var bestBySys = new Dictionary<string, ScoredHit>(StringComparer.OrdinalIgnoreCase);

        void Record(string sysId, string? cycId, int score)
        {
            if (score <= 0) return;
            if (!bestBySys.TryGetValue(sysId, out var prev) || score > prev.Score)
                bestBySys[sysId] = new(sysId, cycId, score);
        }

        foreach (var r in PhraseRules)
        {
            var m = Regex.Matches(cleanedTask, r.Pattern, RegexOptions.IgnoreCase);
            if (m.Count > 0) Record(r.SystemId, r.CycleId, r.Weight + m.Count * 12);
        }

        foreach (var c in snap.Cycles)
        {
            if (string.IsNullOrWhiteSpace(c.MatchRegex)) continue;
            var m = Regex.Matches(cleanedTask, c.MatchRegex, RegexOptions.IgnoreCase);
            if (m.Count > 0) Record(c.SystemId, c.Id, 45 + m.Count * 15);
        }

        foreach (var s in snap.Systems)
        {
            if (string.IsNullOrWhiteSpace(s.Keywords)) continue;
            var m = Regex.Matches(cleanedTask, s.Keywords, RegexOptions.IgnoreCase);
            if (m.Count > 0) Record(s.Id, null, 20 + m.Count * 10);
        }

        return bestBySys.Values.OrderByDescending(x => x.Score).ToArray();
    }

    private PromptSecondarySystemDto[] BuildSecondarySystems(DevCyclesPayloadDto snap, ScoredHit[] hits)
    {
        if (hits.Length == 0) return [];
        var repo = _options.Config.RepoRoot;
        var list = new List<PromptSecondarySystemDto>(hits.Length);
        foreach (var h in hits)
        {
            var s = snap.Systems.FirstOrDefault(x => x.Id == h.SystemId);
            if (s is null) continue;
            var c = !string.IsNullOrWhiteSpace(h.CycleId)
                ? snap.Cycles.FirstOrDefault(x => x.Id == h.CycleId)
                : snap.Cycles.FirstOrDefault(x => x.SystemId == s.Id);
            var files = GetCycleCoreFiles(s.Id, c?.Id)
                .Where(rel => File.Exists(Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar))))
                .Take(3).ToArray();
            var guards = (c?.NeverDo ?? []).Take(2).ToArray();
            list.Add(new(s.Id, s.Label, c?.Id ?? "", c?.Name ?? s.Label, files, guards));
        }
        return list.ToArray();
    }

    private static DevCycleDto? PickBestCycleForTask(DevCycleDto[] candidates, string task)
    {
        if (candidates.Length == 0 || string.IsNullOrWhiteSpace(task)) return candidates.FirstOrDefault();
        DevCycleDto? best = null; var bestScore = 0;
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c.MatchRegex)) continue;
            var n = Regex.Matches(task, c.MatchRegex, RegexOptions.IgnoreCase).Count;
            if (n > bestScore) { bestScore = n; best = c; }
        }
        return best ?? candidates[0];
    }

    private PromptFileLinkDto[] BuildRelevantFiles(
        GameSystemDefDto sys, DevCycleDto? cyc, SystemGraphMeta meta, string task)
    {
        var repo = _options.Config.RepoRoot;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<PromptFileLinkDto>();

        void AddFile(string rel, string reason)
        {
            var norm = rel.Replace('\\', '/').Trim().TrimStart('/');
            if (string.IsNullOrWhiteSpace(norm) || norm.EndsWith('/') || !seen.Add(norm)) return;
            var full = Path.Combine(repo, norm.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) return;
            list.Add(new(norm, reason, true));
        }

        var idx = !string.IsNullOrWhiteSpace(task) ? GetRepoFileIndex(repo) : [];
        // Pin any literal filename mentioned in a pasted stack trace FIRST so it never gets trimmed by the 8-file cap
        if (!string.IsNullOrWhiteSpace(task))
        {
            foreach (Match fm in Regex.Matches(task, @"\b([A-Za-z0-9_.-]+\.(?:cs|ps1|py|js|mjs|json|md))\b", RegexOptions.IgnoreCase))
            {
                var fname = fm.Groups[1].Value;
                var hit = idx.FirstOrDefault(p => p.EndsWith("/" + fname, StringComparison.OrdinalIgnoreCase) || p.Equals(fname, StringComparison.OrdinalIgnoreCase));
                if (hit is not null) AddFile(hit, "Named in task");
            }
        }

        if (cyc is not null && !string.IsNullOrWhiteSpace(cyc.DocPath))
            AddFile(cyc.DocPath, "Runbook");

        foreach (var f in GetCycleCoreFiles(sys.Id, cyc?.Id))
            AddFile(f, "Core");

        if (cyc is not null)
        {
            foreach (var st in cyc.Steps)
            {
                foreach (var sc in st.Scripts)
                {
                    var m = Regex.Match(sc, @"((?:Assets|scripts|tools|docs|artifacts|AgentScripts)/[A-Za-z0-9_./\-]+\.[A-Za-z0-9]+)");
                    if (m.Success) AddFile(m.Groups[1].Value, st.Label);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(task))
        {
            var wantsDeepSeek = task.Contains("deepseek", StringComparison.OrdinalIgnoreCase);
            var tokens = Regex.Matches(StripNegatedClauses(task).ToLowerInvariant(), @"[a-z0-9_-]{4,}")
                .Select(m => m.Value).Where(t => !StopWords.Contains(t)).Distinct().Take(6).ToArray();
            if (tokens.Length > 0)
            {
                var scored = new List<(string Path, int Score)>();
                foreach (var f in idx)
                {
                    if (seen.Contains(f)) continue;
                    if (!wantsDeepSeek && f.Contains("DeepSeek", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!meta.PreferredRoots.Any(r => f.StartsWith(r, StringComparison.OrdinalIgnoreCase))) continue;
                    var nameWords = SplitFileTokens(Path.GetFileNameWithoutExtension(f));
                    var score = 0;
                    foreach (var tok in tokens) if (nameWords.Contains(tok)) score += tok.Length * 3;
                    if (score > 0) scored.Add((f, score));
                }
                foreach (var hit in scored.OrderByDescending(x => x.Score).Take(2))
                    AddFile(hit.Path, "Task match");
            }
        }

        return list.Take(8).ToArray();
    }

    private PromptConflictDto[] BuildConflicts(
        GameSystemDefDto sys, DevCycleDto? cyc, SystemGraphMeta meta, PromptSecondarySystemDto[] secondary)
    {
        var list = new List<PromptConflictDto>(meta.StaticConflicts);
        foreach (var sec in secondary)
        {
            var sm = GetSystemMeta(sec.SystemId);
            foreach (var sc in sm.StaticConflicts.Where(x => x.Severity == "critical").Take(1))
                if (!list.Any(x => x.System == sc.System)) list.Add(sc);
        }

        var usesBlender = cyc is not null && cyc.Gate.Contains("Blender", StringComparison.OrdinalIgnoreCase);
        var usesUnity = cyc is not null && cyc.Gate.Contains("Unity", StringComparison.OrdinalIgnoreCase);
        try
        {
            var live = _claude.GetLiveSessions(10, 45, 2);
            foreach (var s in live)
            {
                if (!s.Running) continue;
                var hay = $"{s.Title} {s.Summary} {s.ActiveTool}";
                var sameSys = !string.IsNullOrWhiteSpace(sys.Keywords) && Regex.IsMatch(hay, sys.Keywords, RegexOptions.IgnoreCase);
                var unityHit = usesUnity && Regex.IsMatch(hay, @"unity|world build|wb baseline|world_gen|slot", RegexOptions.IgnoreCase);
                var blenderHit = usesBlender && Regex.IsMatch(hay, @"blender|prop|garment|retopo|kit", RegexOptions.IgnoreCase);
                if (sameSys || unityHit || blenderHit)
                    list.Add(new("live-chat", "critical", s.Title, $"Running right now ({s.Status}) — do not edit shared files or interrupt its slot."));
            }
        }
        catch { /* best-effort live scan */ }

        return list.Take(6).ToArray();
    }

    private static (string Id, string Reason) ResolveRecommendedTarget(
        GameSystemDefDto sys, DevCycleDto? cyc, SystemGraphMeta meta, string task)
    {
        if (cyc is not null && cyc.Id.Equals("offline-world-lab", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(task, @"\broad[-\s]*(audit|probe|qa|regression)\b|\bdrivability\b|\btraffic\s*(probe|jam|cars?)\b|\bfloating\s*roads?\b|\bsteep\s*grades?\b", RegexOptions.IgnoreCase))
            return ("antigravity:game-sim", "Game Sim owns Road QA, Traffic Probe & WorldSim visual audits");
        if (cyc is not null && cyc.Id.Equals("orch-hub-dev", StringComparison.OrdinalIgnoreCase))
            return ("antigravity:orch-lab", "Orch Lab owns Grand Orchestrator Hub, Playground, Prompt Builder & Link PC");
        return (meta.DefaultTargetId, meta.TargetReason);
    }

    private string[] GetRepoFileIndex(string repo)
    {
        lock (_idxLock)
        {
            if (_repoFileIndex.Length > 0 && (DateTime.UtcNow - _idxBuiltUtc) < TimeSpan.FromMinutes(2))
                return _repoFileIndex;
            var roots = new[] { "docs", "scripts\\orch", "scripts\\blender", "tools\\orch-hub\\src", "Assets\\01_Game", "Assets\\Editor" };
            var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cs", ".ps1", ".js", ".mjs", ".py", ".md", ".json" };
            var files = new List<string>(1024);
            foreach (var sub in roots)
            {
                var full = Path.Combine(repo, sub);
                if (!Directory.Exists(full)) continue;
                try
                {
                    foreach (var path in Directory.EnumerateFiles(full, "*.*", SearchOption.AllDirectories))
                    {
                        if (path.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                            || path.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase)
                            || path.Contains("\\dist\\", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!exts.Contains(Path.GetExtension(path))) continue;
                        files.Add(Path.GetRelativePath(repo, path).Replace('\\', '/'));
                        if (files.Count >= 2500) break;
                    }
                }
                catch { }
            }
            _repoFileIndex = files.ToArray();
            _idxBuiltUtc = DateTime.UtcNow;
            return _repoFileIndex;
        }
    }
}
