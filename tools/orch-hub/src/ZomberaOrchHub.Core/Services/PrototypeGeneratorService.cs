using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed class PrototypeGeneratorService
{
    private const int MaxConcurrentRuns = 2;

    private static readonly Regex SafeIdRx = new(@"^proto-[a-z0-9]{6,20}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly HashSet<string> AllowedKinds = new(StringComparer.OrdinalIgnoreCase) { "html-ui", "three-3d", "unity-csharp" };
    private static readonly HashSet<string> AllowedEfforts = new(StringComparer.OrdinalIgnoreCase) { "medium", "high" };
    private static readonly Dictionary<string, string> PreviewMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".htm"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8", [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8", [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml", [".png"] = "image/png", [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg", [".webp"] = "image/webp", [".txt"] = "text/plain; charset=utf-8",
        [".md"] = "text/markdown; charset=utf-8", [".cs"] = "text/plain; charset=utf-8",
        [".uxml"] = "application/xml; charset=utf-8", [".uss"] = "text/css; charset=utf-8"
    };
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HubOptions _options;
    private readonly OrchMediaService _media;
    private readonly string? _codexOverride;
    private readonly object _sync = new();
    private readonly Dictionary<string, DateTime> _runningStarted = new(StringComparer.OrdinalIgnoreCase);

    public PrototypeGeneratorService(HubOptions options, OrchMediaService media) : this(options, media, null) { }

    public PrototypeGeneratorService(HubOptions options, OrchMediaService media, string? codexExeOverride)
    {
        _options = options;
        _media = media;
        _codexOverride = codexExeOverride;
    }

    public string PrototypesRoot => Path.Combine(_options.HubDataDir, "prototypes");

    public object List(string? area, int limit = 30)
    {
        limit = Math.Clamp(limit, 1, 100);
        var items = LoadAllRecords();
        var normArea = string.IsNullOrWhiteSpace(area) ? "all" : area.Trim().ToLowerInvariant();
        if (normArea != "all")
            items = items.Where(x => x.Area.Equals(normArea, StringComparison.OrdinalIgnoreCase) || x.Area == "all").ToList();

        int runningCount;
        lock (_sync) { runningCount = _runningStarted.Count; }
        var codexPath = ResolveCodexExe();
        return new
        {
            ok = true,
            codexAvailable = !string.IsNullOrEmpty(codexPath),
            codexPath = string.IsNullOrEmpty(codexPath) ? "" : Path.GetFileName(codexPath),
            runningCount,
            items = items.Take(limit).Select(ToDto).ToList()
        };
    }

    public (int Code, object Body) Get(string id)
    {
        if (!IsValidId(id)) return (400, new { ok = false, error = "Invalid prototype ID." });
        var rec = LoadRecord(id);
        return rec is null ? (404, new { ok = false, error = "Prototype not found." }) : (200, new { ok = true, item = ToDto(rec) });
    }

    public (int Code, object Body) StartAsync(CreatePrototypeRequest? req, string actor, HubEventBroadcaster broadcaster)
    {
        if (req is null) return (400, new { ok = false, error = "Missing prototype request." });
        var desc = (req.Description ?? "").Replace("\r\n", "\n").Trim();
        if (string.IsNullOrWhiteSpace(desc)) return (400, new { ok = false, error = "Description is required." });
        if (desc.Length > 6000) return (400, new { ok = false, error = "Description max 6000 chars." });

        var kind = string.IsNullOrWhiteSpace(req.Kind) ? "html-ui" : req.Kind.Trim().ToLowerInvariant();
        if (!AllowedKinds.Contains(kind)) return (400, new { ok = false, error = "Invalid prototype kind." });
        var effort = string.IsNullOrWhiteSpace(req.Effort) ? "high" : req.Effort.Trim().ToLowerInvariant();
        if (!AllowedEfforts.Contains(effort)) effort = "high";
        var area = string.IsNullOrWhiteSpace(req.Area) ? "all" : req.Area.Trim().ToLowerInvariant();

        var codexExe = ResolveCodexExe();
        if (string.IsNullOrEmpty(codexExe))
            return (503, new { ok = false, error = "Codex CLI (codex.exe) was not found on this host." });

        byte[]? imgBytes = null;
        string imgExt = ".png";
        if (!string.IsNullOrWhiteSpace(req.ImageData))
        {
            var parsed = PrototypeGeneratorHelpers.DecodeAndValidateImage(req.ImageData);
            if (!parsed.Ok) return (400, new { ok = false, error = parsed.Error });
            imgBytes = parsed.Bytes;
            imgExt = parsed.Ext;
        }
        else if (!string.IsNullOrWhiteSpace(req.MediaId))
        {
            var med = _media.ReadChatMedia(req.MediaId);
            if (!med.Ok || med.Bytes is null) return (400, new { ok = false, error = "Referenced media screenshot not found." });
            imgBytes = med.Bytes;
            imgExt = med.Mime?.Contains("jpeg") == true ? ".jpg" : (med.Mime?.Contains("webp") == true ? ".webp" : ".png");
        }

        lock (_sync)
        {
            if (_runningStarted.Count >= MaxConcurrentRuns)
                return (409, new { ok = false, error = $"Already running {MaxConcurrentRuns} Codex prototypes. Wait for one to finish." });
        }

        var id = "proto-" + Guid.NewGuid().ToString("N")[..10];
        var jobDir = Path.Combine(PrototypesRoot, id);
        var outDir = Path.Combine(jobDir, "out");
        Directory.CreateDirectory(outDir);

        string? inputImagePath = null;
        if (imgBytes is not null)
        {
            inputImagePath = Path.Combine(jobDir, "input" + imgExt);
            File.WriteAllBytes(inputImagePath, imgBytes);
        }

        var title = !string.IsNullOrWhiteSpace(req.Title) ? req.Title.Trim() : DeriveTitle(desc);
        if (title.Length > 72) title = title[..72];

        var rec = new PrototypeJobRecord
        {
            Id = id, Title = title, Description = desc, Kind = kind, Area = area,
            Effort = effort, Model = "gpt-6.2-astra",
            Author = string.IsNullOrWhiteSpace(actor) ? "User" : actor.Trim(),
            Status = "running", CreatedUtc = NowIso(),
            HasImage = inputImagePath is not null, InputExt = imgExt, OutDir = outDir
        };

        var briefText = PrototypeGeneratorHelpers.BuildPrototypeBrief(rec);
        File.WriteAllText(Path.Combine(jobDir, "brief.md"), briefText, new UTF8Encoding(false));
        SaveRecord(rec);

        lock (_sync) { _runningStarted[id] = DateTime.UtcNow; }
        broadcaster.Publish("prototype-updated", new { action = "started", id, area, title, actor = rec.Author });
        broadcaster.Publish("toast", new { actor = rec.Author, message = $"{rec.Author} sent prototype '{title}' to Codex" });

        _ = Task.Run(() => RunCodexPrototypeBackground(codexExe, rec, briefText, inputImagePath, jobDir, broadcaster));
        return (202, new { ok = true, item = ToDto(rec) });
    }

    public (int Code, object Body) Delete(string id)
    {
        if (!IsValidId(id)) return (400, new { ok = false, error = "Invalid prototype ID." });
        lock (_sync)
        {
            if (_runningStarted.ContainsKey(id))
                return (409, new { ok = false, error = "Cannot delete while Codex is actively building it." });
        }
        var dir = Path.Combine(PrototypesRoot, id);
        if (!Directory.Exists(dir)) return (404, new { ok = false, error = "Prototype not found." });
        try { Directory.Delete(dir, recursive: true); } catch { }
        return (200, new { ok = true, deleted = id });
    }

    public StaticFileResult ResolveInputImage(string id)
    {
        if (!IsValidId(id)) return new(false, 400, "Invalid prototype ID.", null, null, null);
        var rec = LoadRecord(id);
        if (rec is null || !rec.HasImage) return new(false, 404, "No input screenshot.", null, null, null);
        var full = Path.Combine(PrototypesRoot, id, "input" + rec.InputExt);
        if (!File.Exists(full)) return new(false, 404, "Screenshot file missing.", null, null, null);
        PreviewMimes.TryGetValue(rec.InputExt, out var mime);
        return new(true, 200, null, mime ?? "image/png", full, ComputeETag(full));
    }

    public StaticFileResult ResolveOutputFile(string id, string? relPath)
    {
        if (!IsValidId(id)) return new(false, 400, "Invalid prototype ID.", null, null, null);
        var outRoot = Path.Combine(PrototypesRoot, id, "out");
        if (!Directory.Exists(outRoot)) return new(false, 404, "Prototype output not found.", null, null, null);
        var clean = (relPath ?? "").Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(clean)) clean = "index.html";
        if (clean.Contains("..", StringComparison.Ordinal) || clean.IndexOfAny([':', '*', '?', '"', '<', '>', '|']) >= 0)
            return new(false, 400, "Invalid preview path.", null, null, null);
        var full = Path.GetFullPath(Path.Combine(outRoot, clean.Replace('/', Path.DirectorySeparatorChar)));
        var normRoot = Path.GetFullPath(outRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase))
            return new(false, 400, "Path escapes prototype output folder.", null, null, null);
        if (!File.Exists(full)) return new(false, 404, "Preview file not found.", null, null, null);
        if (!PreviewMimes.TryGetValue(Path.GetExtension(full), out var mime))
            return new(false, 403, "File type not allowed.", null, null, null);
        return new(true, 200, null, mime, full, ComputeETag(full));
    }

    private void RunCodexPrototypeBackground(
        string codexExe, PrototypeJobRecord rec, string briefText,
        string? inputImagePath, string jobDir, HubEventBroadcaster broadcaster)
    {
        var sw = Stopwatch.StartNew();
        var resultPath = Path.Combine(jobDir, "result.md");
        string reply = "", err = "";

        try
        {
            var launch = PrototypeGeneratorHelpers.BuildCodexLaunch(codexExe, rec.OutDir, rec.Model, rec.Effort, inputImagePath, resultPath);
            var psi = new ProcessStartInfo
            {
                FileName = launch.FileName, Arguments = launch.Arguments, WorkingDirectory = rec.OutDir,
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) { err = "Failed to start codex.exe."; }
            else
            {
                var bytes = new UTF8Encoding(false).GetBytes(briefText + "\n");
                proc.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                proc.StandardInput.BaseStream.Flush();
                proc.StandardInput.Close();

                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(15 * 60 * 1000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    err = "Codex prototype timed out after 15 minutes.";
                }
                else
                {
                    var stdout = (outTask.GetAwaiter().GetResult() ?? "").Trim();
                    var stderr = (errTask.GetAwaiter().GetResult() ?? "").Trim();
                    if (File.Exists(resultPath)) reply = File.ReadAllText(resultPath, Encoding.UTF8).Trim();
                    if (string.IsNullOrWhiteSpace(reply)) reply = stdout;
                    if (proc.ExitCode != 0 && string.IsNullOrWhiteSpace(reply))
                        err = string.IsNullOrWhiteSpace(stderr) ? $"Codex exited with code {proc.ExitCode}" : Trunc(stderr, 600);
                }
            }
        }
        catch (Exception ex) { err = Trunc(ex.Message, 400); }

        sw.Stop();
        var outFiles = ListRelativeOutputFiles(rec.OutDir);
        var htmlPick = outFiles.FirstOrDefault(f => f.Equals("index.html", StringComparison.OrdinalIgnoreCase))
            ?? outFiles.FirstOrDefault(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) ?? "";

        rec.ElapsedSec = Math.Max(1, (int)Math.Round(sw.Elapsed.TotalSeconds));
        rec.CompletedUtc = NowIso();
        rec.OutputFiles = outFiles;
        rec.HasPreviewHtml = !string.IsNullOrEmpty(htmlPick);
        rec.PreviewRelPath = htmlPick;
        rec.CodexResult = Trunc(reply, 12000);
        rec.Error = err;
        rec.Status = string.IsNullOrEmpty(err) ? "completed" : "failed";
        SaveRecord(rec);

        lock (_sync) { _runningStarted.Remove(rec.Id); }
        broadcaster.Publish("prototype-updated", new { action = rec.Status, id = rec.Id, area = rec.Area, title = rec.Title });
        var toastMsg = rec.Status == "completed"
            ? $"Codex prototype ready: {rec.Title} ({outFiles.Count} files)"
            : $"Codex prototype failed: {rec.Title}";
        broadcaster.Publish("toast", new { actor = "Codex", message = toastMsg });
    }

    private object ToDto(PrototypeJobRecord r)
    {
        int liveElapsed = r.ElapsedSec;
        lock (_sync)
        {
            if (r.Status == "running" && _runningStarted.TryGetValue(r.Id, out var st))
                liveElapsed = Math.Max(0, (int)(DateTime.UtcNow - st).TotalSeconds);
        }
        return new
        {
            id = r.Id, title = r.Title, description = r.Description, kind = r.Kind, area = r.Area,
            effort = r.Effort, model = r.Model, author = r.Author, status = r.Status,
            createdUtc = r.CreatedUtc, completedUtc = r.CompletedUtc, elapsedSec = liveElapsed,
            hasImage = r.HasImage, inputImageUrl = r.HasImage ? $"/api/prototypes/{r.Id}/input" : "",
            hasPreviewHtml = r.HasPreviewHtml,
            previewUrl = r.HasPreviewHtml ? $"/api/prototypes/{r.Id}/preview/{r.PreviewRelPath}" : "",
            outDir = r.OutDir, codexResult = r.CodexResult, error = r.Error, outputFiles = r.OutputFiles
        };
    }

    private List<PrototypeJobRecord> LoadAllRecords()
    {
        var list = new List<PrototypeJobRecord>();
        if (!Directory.Exists(PrototypesRoot)) return list;
        foreach (var dir in Directory.EnumerateDirectories(PrototypesRoot, "proto-*"))
        {
            var rec = LoadRecord(Path.GetFileName(dir));
            if (rec is not null) list.Add(rec);
        }
        return list.OrderByDescending(r => r.CreatedUtc, StringComparer.Ordinal).ToList();
    }

    private PrototypeJobRecord? LoadRecord(string id)
    {
        var p = Path.Combine(PrototypesRoot, id, "meta.json");
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<PrototypeJobRecord>(File.ReadAllText(p, Encoding.UTF8), JsonOpts); }
        catch { return null; }
    }

    private void SaveRecord(PrototypeJobRecord rec)
    {
        var dir = Path.Combine(PrototypesRoot, rec.Id);
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, "meta.json");
        var tmp = p + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(rec, JsonOpts) + "\n", new UTF8Encoding(false));
        File.Move(tmp, p, overwrite: true);
    }

    private static List<string> ListRelativeOutputFiles(string outDir)
    {
        if (!Directory.Exists(outDir)) return [];
        return Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(outDir, f).Replace('\\', '/'))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(80).ToList();
    }

    public string ResolveCodexExe()
    {
        if (!string.IsNullOrWhiteSpace(_codexOverride) && File.Exists(_codexOverride)) return _codexOverride;
        var env = Environment.GetEnvironmentVariable("ORCH_CODEX_ENTRY");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var nm in new[] { "codex.exe", "codex.cmd" })
            {
                var p = Path.Combine(d.Trim(), nm);
                if (File.Exists(p)) return p;
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var extRoot in new[] { Path.Combine(home, ".cursor", "extensions"), Path.Combine(home, ".vscode", "extensions"), Path.Combine(home, ".antigravity", "extensions") })
        {
            if (!Directory.Exists(extRoot)) continue;
            var hit = Directory.EnumerateDirectories(extRoot, "openai.chatgpt-*")
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "bin", "windows-x86_64", "codex.exe"))
                .FirstOrDefault(File.Exists);
            if (!string.IsNullOrEmpty(hit)) return hit;
        }
        return "";
    }

    private static string DeriveTitle(string desc)
    {
        var first = desc.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "Codex Prototype";
        return first.Length <= 56 ? first : first[..56].TrimEnd() + "...";
    }

    private static bool IsValidId(string? id) => !string.IsNullOrWhiteSpace(id) && SafeIdRx.IsMatch(id.Trim());
    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "...";
    private static string NowIso() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    private static string ComputeETag(string path)
    {
        var fi = new FileInfo(path);
        return "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}")))[..16] + "\"";
    }
}
