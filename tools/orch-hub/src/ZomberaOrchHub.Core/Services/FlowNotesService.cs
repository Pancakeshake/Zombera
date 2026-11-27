using System.Globalization;
using System.Text;
using System.Text.Json;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record FlowNoteReply(
    string Id,
    string Author,
    string Text,
    string CreatedUtc);

public sealed class FlowNoteRecord
{
    public string Id { get; set; } = "";
    public string Area { get; set; } = "all";
    public string Kind { get; set; } = "note";
    public string Text { get; set; } = "";
    public string Author { get; set; } = "";
    public string ForUser { get; set; } = "";
    public bool Resolved { get; set; }
    public string ResolvedBy { get; set; } = "";
    public string ResolvedUtc { get; set; } = "";
    public string CreatedUtc { get; set; } = "";
    public string UpdatedUtc { get; set; } = "";
    public double? X { get; set; }
    public double? Y { get; set; }
    public List<FlowNoteReply> Replies { get; set; } = [];
}

public sealed record CreateFlowNoteRequest(
    string? Area,
    string? Kind,
    string? Text,
    string? ForUser,
    double? X,
    double? Y);

public sealed record UpdateFlowNoteRequest(
    string? Area,
    string? Kind,
    string? Text,
    string? ForUser,
    bool? Resolved,
    double? X,
    double? Y,
    bool? ResetPosition);

public sealed record ReplyFlowNoteRequest(string? Text);

public sealed class FlowNotesService
{
    private const int MaxNotes = 500;
    private const int MaxRepliesPerNote = 100;
    private const int MaxTextChars = 2000;

    private static readonly HashSet<string> ValidAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "all", "orch-dev", "world", "props", "buildings", "characters", "gameplay", "testing", "orch"
    };

    private static readonly HashSet<string> ValidKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "note", "handoff", "blocker", "idea"
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HubOptions _options;
    private readonly object _sync = new();
    private List<FlowNoteRecord>? _notes;

    public FlowNotesService(HubOptions options) => _options = options;

    public string StorePath => Path.Combine(_options.HubDataDir, "flow-notes.json");

    public object List(string? area, bool includeResolved, string currentUser, object onlineUsers)
    {
        lock (_sync)
        {
            var all = LoadUnlocked();
            var normArea = string.IsNullOrWhiteSpace(area) ? "all" : area.Trim().ToLowerInvariant();
            IEnumerable<FlowNoteRecord> q = all;
            if (normArea != "all")
            {
                q = q.Where(n => n.Area.Equals(normArea, StringComparison.OrdinalIgnoreCase) || n.Area == "all");
            }
            if (!includeResolved) q = q.Where(n => !n.Resolved);

            var ordered = q
                .OrderBy(n => n.Resolved ? 1 : 0)
                .ThenByDescending(n => n.UpdatedUtc, StringComparer.Ordinal)
                .ToList();

            var byArea = ComputeByAreaCounts(all);
            int openCount = all.Count(n => !n.Resolved);
            int resolvedCount = all.Count - openCount;

            return new
            {
                ok = true,
                currentUser,
                onlineUsers,
                openCount,
                resolvedCount,
                byArea,
                notes = ordered
            };
        }
    }

    public (int Code, object Body, FlowNoteRecord? Created) Create(CreateFlowNoteRequest? req, string author)
    {
        if (req is null) return (400, new { ok = false, error = "missing note payload" }, null);
        var text = CleanText(req.Text);
        if (string.IsNullOrWhiteSpace(text)) return (400, new { ok = false, error = "Note text cannot be empty." }, null);

        var area = NormalizeArea(req.Area);
        if (area is null) return (400, new { ok = false, error = "Invalid area." }, null);
        var kind = NormalizeKind(req.Kind);

        lock (_sync)
        {
            var all = LoadUnlocked();
            if (all.Count >= MaxNotes)
            {
                var oldestResolved = all.Where(n => n.Resolved).OrderBy(n => n.UpdatedUtc, StringComparer.Ordinal).FirstOrDefault();
                if (oldestResolved is not null) all.Remove(oldestResolved);
                else return (400, new { ok = false, error = $"Maximum {MaxNotes} active notes reached." }, null);
            }

            var now = NowIso();
            var note = new FlowNoteRecord
            {
                Id = "note-" + Guid.NewGuid().ToString("N")[..10],
                Area = area,
                Kind = kind,
                Text = text,
                Author = CleanUser(author),
                ForUser = CleanUser(req.ForUser, allowEmpty: true),
                Resolved = false,
                CreatedUtc = now,
                UpdatedUtc = now,
                X = IsFiniteCoord(req.X) ? Math.Round(req.X!.Value, 1) : null,
                Y = IsFiniteCoord(req.Y) ? Math.Round(req.Y!.Value, 1) : null,
                Replies = []
            };
            all.Insert(0, note);
            SaveUnlocked(all);
            return (200, new { ok = true, note, openCount = all.Count(n => !n.Resolved), byArea = ComputeByAreaCounts(all) }, note);
        }
    }

    public (int Code, object Body, FlowNoteRecord? Note) AddReply(string id, ReplyFlowNoteRequest? req, string author)
    {
        var text = CleanText(req?.Text);
        if (string.IsNullOrWhiteSpace(text)) return (400, new { ok = false, error = "Reply cannot be empty." }, null);

        lock (_sync)
        {
            var all = LoadUnlocked();
            var note = all.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (note is null) return (404, new { ok = false, error = "Note not found." }, null);
            if (note.Replies.Count >= MaxRepliesPerNote)
                return (400, new { ok = false, error = "Reply limit reached for this note." }, null);

            var now = NowIso();
            var reply = new FlowNoteReply("rep-" + Guid.NewGuid().ToString("N")[..8], CleanUser(author), text, now);
            note.Replies.Add(reply);
            note.UpdatedUtc = now;
            SaveUnlocked(all);
            return (200, new { ok = true, note, reply }, note);
        }
    }

    public (int Code, object Body, FlowNoteRecord? Note) Update(string id, UpdateFlowNoteRequest? req, string actor)
    {
        if (req is null) return (400, new { ok = false, error = "missing update payload" }, null);

        lock (_sync)
        {
            var all = LoadUnlocked();
            var note = all.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (note is null) return (404, new { ok = false, error = "Note not found." }, null);

            if (req.Area is not null)
            {
                var area = NormalizeArea(req.Area);
                if (area is null) return (400, new { ok = false, error = "Invalid area." }, null);
                note.Area = area;
            }
            if (req.Kind is not null) note.Kind = NormalizeKind(req.Kind);
            if (req.Text is not null)
            {
                var t = CleanText(req.Text);
                if (string.IsNullOrWhiteSpace(t)) return (400, new { ok = false, error = "Note text cannot be empty." }, null);
                note.Text = t;
            }
            if (req.ForUser is not null) note.ForUser = CleanUser(req.ForUser, allowEmpty: true);

            var now = NowIso();
            if (req.Resolved.HasValue)
            {
                note.Resolved = req.Resolved.Value;
                note.ResolvedBy = note.Resolved ? CleanUser(actor) : "";
                note.ResolvedUtc = note.Resolved ? now : "";
            }
            if (req.ResetPosition == true)
            {
                note.X = null;
                note.Y = null;
            }
            else if (IsFiniteCoord(req.X) && IsFiniteCoord(req.Y))
            {
                note.X = Math.Round(req.X!.Value, 1);
                note.Y = Math.Round(req.Y!.Value, 1);
            }

            note.UpdatedUtc = now;
            SaveUnlocked(all);
            return (200, new { ok = true, note, openCount = all.Count(n => !n.Resolved), byArea = ComputeByAreaCounts(all) }, note);
        }
    }

    public (int Code, object Body) Delete(string id)
    {
        lock (_sync)
        {
            var all = LoadUnlocked();
            var removed = all.RemoveAll(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (removed == 0) return (404, new { ok = false, error = "Note not found." });
            SaveUnlocked(all);
            return (200, new { ok = true, deleted = id, openCount = all.Count(n => !n.Resolved), byArea = ComputeByAreaCounts(all) });
        }
    }

    private List<FlowNoteRecord> LoadUnlocked()
    {
        if (_notes is not null) return _notes;
        if (!File.Exists(StorePath)) { _notes = []; return _notes; }
        try
        {
            var raw = File.ReadAllText(StorePath, Encoding.UTF8);
            _notes = JsonSerializer.Deserialize<List<FlowNoteRecord>>(raw, JsonOpts) ?? [];
        }
        catch { _notes = []; }
        return _notes;
    }

    private void SaveUnlocked(List<FlowNoteRecord> notes)
    {
        var dir = Path.GetDirectoryName(StorePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = StorePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(notes, JsonOpts) + "\n", new UTF8Encoding(false));
        File.Move(tmp, StorePath, overwrite: true);
    }

    private static Dictionary<string, int> ComputeByAreaCounts(List<FlowNoteRecord> notes)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in notes)
        {
            if (n.Resolved) continue;
            map[n.Area] = map.TryGetValue(n.Area, out var c) ? c + 1 : 1;
        }
        return map;
    }

    private static string? NormalizeArea(string? area)
    {
        var a = string.IsNullOrWhiteSpace(area) ? "all" : area.Trim().ToLowerInvariant();
        return ValidAreas.Contains(a) ? a : null;
    }

    private static string NormalizeKind(string? kind)
    {
        var k = string.IsNullOrWhiteSpace(kind) ? "note" : kind.Trim().ToLowerInvariant();
        return ValidKinds.Contains(k) ? k : "note";
    }

    private static string CleanText(string? text)
    {
        var s = (text ?? "").Replace("\r\n", "\n").Trim();
        return s.Length > MaxTextChars ? s[..MaxTextChars] : s;
    }

    private static string CleanUser(string? u, bool allowEmpty = false)
    {
        var s = (u ?? "").Trim();
        if (s.Length > 48) s = s[..48];
        return string.IsNullOrEmpty(s) ? (allowEmpty ? "" : "User") : s;
    }

    private static bool IsFiniteCoord(double? v) => v.HasValue && double.IsFinite(v.Value) && Math.Abs(v.Value) < 50000;

    private static string NowIso() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
