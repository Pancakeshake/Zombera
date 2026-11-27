using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed class OrchDevChatConfig
{
    public string ConversationId { get; set; } = AntigravityChatBridgeService.DefaultConversationId;
    public string Label { get; set; } = "Orchestrator Dev (Antigravity)";
    public string Mode { get; set; } = "accept-edits";
    public string UpdatedUtc { get; set; } = "";
}

public sealed record OrchDevChatMessage(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("author")] string Author,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("utc")] string Utc,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("model")] string Model);

public sealed record OrchDevRecentConv(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("updatedUtc")] string UpdatedUtc);
public sealed record OrchDevSendRequest(string? Text);
public sealed record OrchDevConfigRequest(string? ConversationId, string? Label, string? Mode);

public sealed class AntigravityChatBridgeService
{
    public const string DefaultConversationId = "dd01e7a9-865f-4e68-b230-f7bfdd2328e4";

    private static readonly Regex SafeConvIdRx = new(@"^[a-zA-Z0-9_-]{8,96}$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "accept-edits", "auto", "plan"
    };
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HubOptions _options;
    private readonly string? _brainRootOverride;
    private readonly string? _agyExeOverride;
    private readonly object _sync = new();
    private OrchDevChatConfig? _config;
    private bool _busy;
    private string _busyActor = "";
    private string _busyPrompt = "";
    private DateTime _busyStartedUtc = DateTime.MinValue;
    private string _lastError = "";

    public AntigravityChatBridgeService(HubOptions options) : this(options, null, null) { }

    public AntigravityChatBridgeService(HubOptions options, string? brainRootOverride, string? agyExeOverride)
    {
        _options = options;
        _brainRootOverride = brainRootOverride;
        _agyExeOverride = agyExeOverride;
    }

    public string ConfigPath => Path.Combine(_options.HubDataDir, "orch-dev-antigravity.json");
    private string DispatchLogPath => Path.Combine(_options.HubDataDir, "orch-dev-dispatches.jsonl");

    public object GetState(int limit = 24)
    {
        limit = Math.Clamp(limit, 4, 80);
        OrchDevChatConfig cfg;
        bool busy;
        string busyActor, busyPrompt, lastError;
        int busyElapsed = 0;

        lock (_sync)
        {
            cfg = LoadConfigUnlocked();
            busy = _busy;
            busyActor = _busyActor;
            busyPrompt = _busyPrompt;
            lastError = _lastError;
            if (busy && _busyStartedUtc > DateTime.MinValue)
                busyElapsed = Math.Max(0, (int)(DateTime.UtcNow - _busyStartedUtc).TotalSeconds);
        }

        var agyExe = ResolveAgyExe();
        var messages = ReadTranscriptMessages(cfg.ConversationId, limit);
        var dispatches = ReadRecentDispatches(cfg.ConversationId, 8);
        foreach (var d in dispatches)
        {
            if (!messages.Any(m => m.Role == d.Role && string.Equals(m.Text.Trim(), d.Text.Trim(), StringComparison.Ordinal)))
                messages.Add(d);
        }
        messages = messages.OrderBy(m => m.Utc, StringComparer.Ordinal).TakeLast(limit).ToList();

        return new
        {
            ok = true,
            thread = "orch-dev",
            conversationId = cfg.ConversationId,
            shortId = cfg.ConversationId.Length >= 8 ? cfg.ConversationId[..8] : cfg.ConversationId,
            label = cfg.Label,
            mode = cfg.Mode,
            agyAvailable = !string.IsNullOrEmpty(agyExe),
            busy,
            busyActor,
            busyPrompt,
            busyElapsedSec = busyElapsed,
            lastError,
            messages,
            recentConversations = ListRecentConversations(12)
        };
    }

    public List<object> GetThreadTailForApi(int limit = 30)
    {
        OrchDevChatConfig cfg;
        lock (_sync) { cfg = LoadConfigUnlocked(); }
        var msgs = ReadTranscriptMessages(cfg.ConversationId, Math.Clamp(limit, 5, 80));
        return msgs.Select(m => (object)new
        {
            id = m.Id,
            from = m.Author,
            route = m.Role == "assistant" ? "antigravity" : "user",
            utc = m.Utc,
            sourceUtc = m.Utc,
            text = m.Text
        }).ToList();
    }

    public (int Code, object Body) UpdateConfig(OrchDevConfigRequest? req)
    {
        if (req is null) return (400, new { ok = false, error = "Missing config payload." });
        lock (_sync)
        {
            var cfg = LoadConfigUnlocked();
            if (!string.IsNullOrWhiteSpace(req.ConversationId))
            {
                var cid = req.ConversationId.Trim();
                if (!SafeConvIdRx.IsMatch(cid))
                    return (400, new { ok = false, error = "Invalid Antigravity conversation ID." });
                cfg.ConversationId = cid;
            }
            if (!string.IsNullOrWhiteSpace(req.Label))
            {
                var lbl = req.Label.Trim();
                cfg.Label = lbl.Length > 80 ? lbl[..80] : lbl;
            }
            if (!string.IsNullOrWhiteSpace(req.Mode))
            {
                var m = req.Mode.Trim().ToLowerInvariant();
                if (!AllowedModes.Contains(m))
                    return (400, new { ok = false, error = "Mode must be accept-edits, auto, or plan." });
                cfg.Mode = m;
            }
            cfg.UpdatedUtc = NowIso();
            SaveConfigUnlocked(cfg);
            return (200, new { ok = true, conversationId = cfg.ConversationId, label = cfg.Label, mode = cfg.Mode });
        }
    }

    public (int Code, object Body) SendAsync(string? rawText, string actor, HubEventBroadcaster broadcaster, string? conversationIdOverride = null)
    {
        var text = (rawText ?? "").Replace("\r\n", "\n").Trim();
        if (string.IsNullOrWhiteSpace(text)) return (400, new { ok = false, error = "Message cannot be empty." });
        if (text.Length > 16000) return (400, new { ok = false, error = "Message is limited to 16000 characters." });
        if (!string.IsNullOrWhiteSpace(conversationIdOverride) && !SafeConvIdRx.IsMatch(conversationIdOverride.Trim()))
            return (400, new { ok = false, error = "Invalid Antigravity conversation ID." });

        var agyExe = ResolveAgyExe();
        if (string.IsNullOrEmpty(agyExe))
            return (503, new { ok = false, error = "Antigravity CLI (agy.exe) not found on this machine." });

        OrchDevChatConfig cfg;
        lock (_sync)
        {
            cfg = LoadConfigUnlocked();
            if (_busy)
            {
                var secs = Math.Max(1, (int)(DateTime.UtcNow - _busyStartedUtc).TotalSeconds);
                return (409, new { ok = false, error = $"Antigravity is already handling a message from {_busyActor} ({secs}s ago)." });
            }
            _busy = true;
            _busyActor = string.IsNullOrWhiteSpace(actor) ? "User" : actor.Trim();
            _busyPrompt = text.Length > 180 ? text[..180] + "..." : text;
            _busyStartedUtc = DateTime.UtcNow;
            _lastError = "";
        }

        var convId = !string.IsNullOrWhiteSpace(conversationIdOverride) ? conversationIdOverride.Trim() : cfg.ConversationId;
        var mode = cfg.Mode;
        var cleanActor = string.IsNullOrWhiteSpace(actor) ? "User" : actor.Trim();
        var msgId = "odev-" + Guid.NewGuid().ToString("N")[..10];
        AppendDispatch(new OrchDevChatMessage(msgId, "user", cleanActor, text, NowIso(), "hub-dispatch", convId));
        broadcaster.Publish("orch-dev-updated", new { action = "sending", conversationId = convId, actor = cleanActor });
        broadcaster.Publish("toast", new { actor = cleanActor, message = $"{cleanActor} sent a message to Orchestrator Dev (Antigravity)" });

        _ = Task.Run(() => RunAgyTurnBackground(agyExe, convId, mode, cleanActor, text, broadcaster));
        return (202, new
        {
            ok = true,
            status = "queued",
            message = $"Routed to Antigravity chat {convId[..Math.Min(8, convId.Length)]}",
            conversationId = convId,
            id = msgId
        });
    }

    private void RunAgyTurnBackground(string agyExe, string convId, string mode, string actor, string text, HubEventBroadcaster broadcaster)
    {
        string reply = "";
        string err = "";
        try
        {
            var prompt = $"[From {actor} via Grand Orchestrator Hub · Orchestrator Dev]\n\n{text}\n";
            var args = BuildAgyArgs(agyExe, convId, mode);
            var psi = new ProcessStartInfo
            {
                FileName = args.FileName,
                Arguments = args.Arguments,
                WorkingDirectory = Directory.Exists(_options.Config.RepoRoot) ? _options.Config.RepoRoot : Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.Environment.Remove("ANTIGRAVITY_CONVERSATION_ID");
            psi.Environment.Remove("ANTIGRAVITY_TRAJECTORY_ID");
            psi.Environment.Remove("ANTIGRAVITY_SOURCE_METADATA");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                err = "Failed to launch agy.exe process.";
            }
            else
            {
                var bytes = new UTF8Encoding(false).GetBytes(prompt);
                proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                proc.StandardInput.BaseStream.Flush();
                proc.StandardInput.Close();

                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(15 * 60 * 1000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    err = "Antigravity turn timed out after 15 minutes.";
                }
                else
                {
                    reply = (outTask.GetAwaiter().GetResult() ?? "").Trim();
                    var stderr = (errTask.GetAwaiter().GetResult() ?? "").Trim();
                    if (proc.ExitCode != 0 && string.IsNullOrWhiteSpace(reply))
                        err = string.IsNullOrWhiteSpace(stderr) ? $"agy.exe exited with code {proc.ExitCode}" : Trunc(stderr, 400);
                }
            }
        }
        catch (Exception ex)
        {
            err = Trunc(ex.Message, 300);
        }

        lock (_sync)
        {
            _busy = false;
            _busyActor = "";
            _busyPrompt = "";
            _lastError = err;
        }

        if (!string.IsNullOrWhiteSpace(reply))
        {
            AppendDispatch(new OrchDevChatMessage("odev-" + Guid.NewGuid().ToString("N")[..10], "assistant", "Antigravity", Trunc(reply, 4000), NowIso(), "hub-reply", convId));
            broadcaster.Publish("toast", new { actor = "Antigravity", message = "Antigravity replied in Orchestrator Dev" });
        }
        else if (!string.IsNullOrWhiteSpace(err))
        {
            AppendDispatch(new OrchDevChatMessage("odev-" + Guid.NewGuid().ToString("N")[..10], "system", "Hub Bridge", "Error: " + err, NowIso(), "hub-error", convId));
        }
        broadcaster.Publish("orch-dev-updated", new { action = "done", conversationId = convId, error = err });
    }

    private static (string FileName, string Arguments) BuildAgyArgs(string exe, string convId, string mode)
    {
        var ext = Path.GetExtension(exe);
        var agyFlags = $"--print --output-format text --mode {mode} --resume {convId}";
        if (ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
            return ("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{exe}\" {agyFlags}");
        if (ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase))
            return ("cmd.exe", $"/d /c \"\"{exe}\" {agyFlags}\"");
        return (exe, agyFlags);
    }

    private List<OrchDevChatMessage> ReadTranscriptMessages(string convId, int limit)
    {
        var list = new List<OrchDevChatMessage>();
        var path = Path.Combine(ResolveBrainRoot(), convId, ".system_generated", "logs", "transcript.jsonl");
        if (!File.Exists(path)) return list;

        try
        {
            var lines = ReadTailLines(path, 384 * 1024);
            int idx = 0;
            foreach (var line in lines)
            {
                idx++;
                if (string.IsNullOrWhiteSpace(line) || line[0] != '{') continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    var type = WorldSeedParser.GetStr(r, "type");
                    var utc = WorldSeedParser.GetStr(r, "created_at");
                    var content = WorldSeedParser.GetStr(r, "content");
                    if (string.IsNullOrWhiteSpace(content)) continue;

                    if (type == "USER_INPUT" && WorldSeedParser.GetStr(r, "source") == "USER_EXPLICIT")
                    {
                        var clean = CleanUserPrompt(content);
                        if (!string.IsNullOrWhiteSpace(clean))
                            list.Add(new OrchDevChatMessage($"tr-u-{idx}", "user", "User", Trunc(clean, 1400), utc, "transcript", ""));
                    }
                    else if (type == "PLANNER_RESPONSE" && !r.TryGetProperty("tool_calls", out _))
                    {
                        var model = WorldSeedParser.GetStr(r, "model");
                        list.Add(new OrchDevChatMessage($"tr-a-{idx}", "assistant", "Antigravity", Trunc(content.Trim(), 2200), utc, "transcript", model));
                    }
                }
                catch { }
            }
        }
        catch { }

        return list.Count > limit ? list[^limit..] : list;
    }

    private List<OrchDevChatMessage> ReadRecentDispatches(string convId, int limit)
    {
        var list = new List<OrchDevChatMessage>();
        if (!File.Exists(DispatchLogPath)) return list;
        try
        {
            foreach (var line in ReadTailLines(DispatchLogPath, 64 * 1024))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var m = JsonSerializer.Deserialize<OrchDevChatMessage>(line, JsonOpts);
                    if (m is not null && (string.IsNullOrEmpty(m.Model) || m.Model.Equals(convId, StringComparison.OrdinalIgnoreCase)))
                        list.Add(m);
                }
                catch { }
            }
        }
        catch { }
        return list.Count > limit ? list[^limit..] : list;
    }

    private List<OrchDevRecentConv> ListRecentConversations(int max)
    {
        var list = new List<OrchDevRecentConv>();
        var root = ResolveBrainRoot();
        if (!Directory.Exists(root)) return list;
        try
        {
            var dirs = new DirectoryInfo(root).EnumerateDirectories()
                .Where(d => SafeConvIdRx.IsMatch(d.Name))
                .Select(d => new { Dir = d, Log = new FileInfo(Path.Combine(d.FullName, ".system_generated", "logs", "transcript.jsonl")) })
                .Where(x => x.Log.Exists)
                .OrderByDescending(x => x.Log.LastWriteTimeUtc)
                .Take(max);

            foreach (var x in dirs)
            {
                var title = ExtractFirstPromptTitle(x.Log.FullName) ?? x.Dir.Name[..Math.Min(8, x.Dir.Name.Length)];
                list.Add(new OrchDevRecentConv(x.Dir.Name, title, x.Log.LastWriteTimeUtc.ToString("o")));
            }
        }
        catch { }
        return list;
    }

    private static string? ExtractFirstPromptTitle(string transcriptPath)
    {
        try
        {
            using var sr = new StreamReader(transcriptPath, Encoding.UTF8);
            for (int i = 0; i < 8 && !sr.EndOfStream; i++)
            {
                var line = sr.ReadLine();
                if (string.IsNullOrWhiteSpace(line) || !line.Contains("USER_INPUT", StringComparison.Ordinal)) continue;
                using var doc = JsonDocument.Parse(line);
                var c = CleanUserPrompt(WorldSeedParser.GetStr(doc.RootElement, "content"));
                if (!string.IsNullOrWhiteSpace(c)) return Trunc(c.Replace('\n', ' '), 64);
            }
        }
        catch { }
        return null;
    }

    private static string CleanUserPrompt(string raw)
    {
        var s = raw.Replace("\r\n", "\n");
        var start = s.IndexOf("<USER_REQUEST>", StringComparison.Ordinal);
        if (start >= 0)
        {
            start += "<USER_REQUEST>".Length;
            var end = s.IndexOf("</USER_REQUEST>", start, StringComparison.Ordinal);
            s = end > start ? s[start..end] : s[start..];
        }
        var meta = s.IndexOf("<ADDITIONAL_METADATA>", StringComparison.Ordinal);
        if (meta >= 0) s = s[..meta];
        return s.Trim();
    }

    private static string[] ReadTailLines(string path, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long len = fs.Length;
        long start = Math.Max(0, len - maxBytes);
        fs.Seek(start, SeekOrigin.Begin);
        using var sr = new StreamReader(fs, Encoding.UTF8);
        if (start > 0) sr.ReadLine(); // drop partial first line
        var txt = sr.ReadToEnd();
        return txt.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private void AppendDispatch(OrchDevChatMessage msg)
    {
        try
        {
            var dir = Path.GetDirectoryName(DispatchLogPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(DispatchLogPath, JsonSerializer.Serialize(msg, JsonOpts).Replace("\r\n", " ").Replace("\n", " ") + "\n", new UTF8Encoding(false));
        }
        catch { }
    }

    private OrchDevChatConfig LoadConfigUnlocked()
    {
        if (_config is not null) return _config;
        if (File.Exists(ConfigPath))
        {
            try { _config = JsonSerializer.Deserialize<OrchDevChatConfig>(File.ReadAllText(ConfigPath, Encoding.UTF8), JsonOpts); }
            catch { }
        }
        _config ??= new OrchDevChatConfig { UpdatedUtc = NowIso() };
        if (string.IsNullOrWhiteSpace(_config.ConversationId)) _config.ConversationId = DefaultConversationId;
        return _config;
    }

    private void SaveConfigUnlocked(OrchDevChatConfig cfg)
    {
        var dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(cfg, JsonOpts) + "\n", new UTF8Encoding(false));
    }

    private string ResolveBrainRoot()
    {
        if (!string.IsNullOrWhiteSpace(_brainRootOverride)) return _brainRootOverride;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "brain");
    }

    private string ResolveAgyExe()
    {
        if (!string.IsNullOrWhiteSpace(_agyExeOverride) && File.Exists(_agyExeOverride)) return _agyExeOverride;
        var testEnv = Environment.GetEnvironmentVariable("ORCH_TEST_AGY_EXE");
        if (!string.IsNullOrWhiteSpace(testEnv) && File.Exists(testEnv)) return testEnv;
        var def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "bin", "agy.exe");
        return File.Exists(def) ? def : "";
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "...";
    private static string NowIso() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
