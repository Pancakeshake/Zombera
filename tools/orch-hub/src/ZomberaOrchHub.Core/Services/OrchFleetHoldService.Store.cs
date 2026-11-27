using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

/// <summary>
/// Event-log reading, validation, state folding, durable append, and derived-file
/// generation for <see cref="OrchFleetHoldService"/>. Matches OrchStore.ps1 schema.
/// </summary>
public sealed partial class OrchFleetHoldService
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly HashSet<string> DeadBookingStates = new(StringComparer.Ordinal)
    {
        "released-pass", "released-fail", "cancelled"
    };

    private sealed class BookingEntry
    {
        public string Id { get; set; } = "";
        public string Owner { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Booking { get; set; } = "";
        public string? Note { get; set; }
        public string State { get; set; } = "booked";
        public string? Holder { get; set; }
        public int BookSeq { get; set; }
        public int? GoSeq { get; set; }
        public int? ReleaseSeq { get; set; }
        public string? Result { get; set; }
        public int? CancelSeq { get; set; }
    }

    private sealed record HoldEntry(string Name, string Reason, string Actor, string Since, int SetSeq);

    private sealed class DecisionEntry
    {
        public string Id { get; set; } = "";
        public string Question { get; set; } = "";
        public string State { get; set; } = "open";
        public int AddSeq { get; set; }
        public int? AnswerSeq { get; set; }
        public int? AnswerUserSeq { get; set; }
        public string? AnsweredBy { get; set; }
        public string? AnsweredAt { get; set; }
        public string? WithdrawReason { get; set; }
    }

    private sealed record EventTailSummary(
        int Seq,
        string Utc,
        string Actor,
        string Cmd,
        string? Id = null,
        string? Name = null,
        string? Result = null,
        int? DeadPid = null);

    private sealed class FoldedStore
    {
        public string Health { get; set; } = "ok";
        public int LastSeq { get; set; }
        public List<BookingEntry> Bookings { get; } = [];
        public Dictionary<string, BookingEntry> ById { get; } = new(StringComparer.Ordinal);
        public List<HoldEntry> Holds { get; set; } = [];
        public List<DecisionEntry> Decisions { get; } = [];
        public List<EventTailSummary> TailEvents { get; } = new(12);
    }

    private static FoldedStore ReadAndFoldStore(string root)
    {
        var store = new FoldedStore();
        var path = Path.Combine(root, "events.jsonl");
        if (!File.Exists(path)) return store;

        var bytes = File.ReadAllBytes(path);
        var lineBounds = SplitLineBounds(bytes);
        for (var i = 0; i < lineBounds.Count; i++)
        {
            var expectedSeq = i + 1;
            var (start, length) = lineBounds[i];
            if (!TryFoldLine(bytes, start, length, expectedSeq, store))
            {
                store.Health = i == lineBounds.Count - 1 ? "tail-corrupt" : "corrupt";
                return store;
            }
        }
        return store;
    }

    private static List<(int Start, int Length)> SplitLineBounds(byte[] bytes)
    {
        var lines = new List<(int, int)>(Math.Max(16, bytes.Length / 140));
        var start = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != 10) continue;
            var len = i - start;
            if (len > 0 && bytes[i - 1] == 13) len--;
            lines.Add((start, len));
            start = i + 1;
        }
        if (start < bytes.Length)
        {
            var len = bytes.Length - start;
            if (len > 0 && bytes[^1] == 13) len--;
            lines.Add((start, len));
        }
        return lines;
    }

    private static bool TryFoldLine(byte[] bytes, int start, int length, int expectedSeq, FoldedStore store)
    {
        string text;
        try { text = StrictUtf8.GetString(bytes, start, length); }
        catch { return false; }

        if (string.IsNullOrWhiteSpace(text) || text.IndexOf('\0') >= 0 || text[0] == '\uFEFF') return false;

        try
        {
            using var doc = JsonDocument.Parse(text);
            var el = doc.RootElement;
            if (el.ValueKind != JsonValueKind.Object) return false;
            if (!TryReadInt(el, "seq", out var seq) || seq != expectedSeq) return false;

            var utc = ReadString(el, "utc");
            var actor = ReadString(el, "actor");
            var cmd = ReadString(el, "cmd");
            if (string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(cmd)) return false;
            if (!DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)) return false;

            store.LastSeq = seq;
            FoldEventIntoState(store, el, seq, utc, actor, cmd);
            PushTail(store.TailEvents, BuildTailSummary(el, seq, utc, actor, cmd));
            return true;
        }
        catch { return false; }
    }

    private static void FoldEventIntoState(FoldedStore store, JsonElement el, int seq, string utc, string actor, string cmd)
    {
        switch (cmd)
        {
            case "queue.book":
            case "queue.go":
            case "queue.release":
            case "queue.cancel":
            case "queue.amend":
                FoldBooking(store, el, seq, cmd);
                break;
            case "hold.set":
                store.Holds.Add(new HoldEntry(ReadString(el, "name"), ReadString(el, "reason"), actor, utc, seq));
                break;
            case "hold.clear":
                var clearName = ReadString(el, "name");
                store.Holds.RemoveAll(h => string.Equals(h.Name, clearName, StringComparison.OrdinalIgnoreCase));
                break;
            case "decide.add":
            case "decide.answer":
            case "decide.withdraw":
                FoldDecision(store, el, seq, utc, actor, cmd);
                break;
        }
    }

    private static void FoldBooking(FoldedStore store, JsonElement el, int seq, string cmd)
    {
        var id = ReadString(el, "id");
        if (cmd == "queue.book")
        {
            var entry = new BookingEntry
            {
                Id = id,
                Owner = ReadString(el, "owner"),
                Kind = ReadString(el, "kind"),
                Booking = ReadString(el, "booking"),
                Note = ReadNullableString(el, "note"),
                BookSeq = seq
            };
            store.Bookings.Add(entry);
            store.ById[id] = entry;
            return;
        }

        if (!store.ById.TryGetValue(id, out var b)) return;
        switch (cmd)
        {
            case "queue.go":
                b.State = "holding";
                b.Holder = b.Owner;
                b.GoSeq = seq;
                break;
            case "queue.release":
                var res = ReadString(el, "result");
                b.State = "released-" + res;
                b.Holder = null;
                b.ReleaseSeq = seq;
                b.Result = res;
                break;
            case "queue.cancel":
                b.State = "cancelled";
                b.Holder = null;
                b.CancelSeq = seq;
                break;
            case "queue.amend":
                if (el.TryGetProperty("booking", out var bp) && bp.ValueKind == JsonValueKind.String) b.Booking = bp.GetString() ?? "";
                if (el.TryGetProperty("note", out var np)) b.Note = np.ValueKind == JsonValueKind.Null ? null : np.ToString();
                break;
        }
    }

    private static void FoldDecision(FoldedStore store, JsonElement el, int seq, string utc, string actor, string cmd)
    {
        var id = ReadString(el, "id");
        if (cmd == "decide.add")
        {
            store.Decisions.Add(new DecisionEntry { Id = id, Question = ReadString(el, "question"), AddSeq = seq });
            return;
        }

        var isWithdraw = cmd == "decide.withdraw";
        foreach (var d in store.Decisions)
        {
            if (!string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase) || d.State != "open") continue;
            d.AnswerSeq = seq;
            d.AnsweredBy = actor;
            d.AnsweredAt = utc;
            if (isWithdraw)
            {
                d.State = "withdrawn";
                d.AnswerUserSeq = null;
                d.WithdrawReason = ReadString(el, "reason");
            }
            else
            {
                d.State = "answered";
                d.AnswerUserSeq = TryReadInt(el, "userSeq", out var uSeq) ? uSeq : null;
            }
        }
    }

    private static void CommitEventsAndDerived(
        string root,
        FoldedStore store,
        List<string> newLines,
        List<EventTailSummary> tail)
    {
        Directory.CreateDirectory(root);
        AppendEventsDurable(Path.Combine(root, "events.jsonl"), newLines);
        WriteDerivedFiles(root, store, tail);
    }

    private static void AppendEventsDurable(string path, List<string> lines)
    {
        if (lines.Count == 0) return;
        var needNewline = false;
        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            using var fsr = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fsr.Seek(-1, SeekOrigin.End);
            if (fsr.ReadByte() != 10) needNewline = true;
        }

        var payload = new StringBuilder(lines.Count * 140);
        if (needNewline) payload.Append('\n');
        foreach (var line in lines) { payload.Append(line).Append('\n'); }

        var bytes = Utf8NoBom.GetBytes(payload.ToString());
        using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        fs.Write(bytes, 0, bytes.Length);
        fs.Flush(flushToDisk: true);
    }

    private static void WriteDerivedFiles(string root, FoldedStore store, List<EventTailSummary> tail)
    {
        var holding = store.Bookings.FirstOrDefault(b => b.State == "holding");
        var stateObj = new
        {
            store = store.Health,
            lastSeq = store.LastSeq,
            holder = holding?.Holder,
            holderBooking = holding?.Id,
            bookings = store.Bookings.Select(b => new
            {
                id = b.Id, owner = b.Owner, kind = b.Kind, booking = b.Booking, note = b.Note,
                state = b.State, holder = b.Holder, bookSeq = b.BookSeq, goSeq = b.GoSeq,
                releaseSeq = b.ReleaseSeq, result = b.Result, cancelSeq = b.CancelSeq
            }).ToArray(),
            holds = store.Holds.Select(h => new
            {
                name = h.Name, reason = h.Reason, actor = h.Actor, since = h.Since, setSeq = h.SetSeq
            }).ToArray(),
            decisions = store.Decisions.Select(FormatDecisionForJson).ToArray()
        };

        WriteTextSafe(Path.Combine(root, "state.json"), JsonSerializer.Serialize(stateObj, IndentedJson) + "\n");
        WriteTextSafe(Path.Combine(root, "STATUS.md"), BuildStatusMarkdown(store, holding, tail) + "\r\n");
    }

    private static Dictionary<string, object?> FormatDecisionForJson(DecisionEntry d)
    {
        var dict = new Dictionary<string, object?>
        {
            ["id"] = d.Id, ["question"] = d.Question, ["state"] = d.State,
            ["addSeq"] = d.AddSeq, ["answerSeq"] = d.AnswerSeq, ["answerUserSeq"] = d.AnswerUserSeq,
            ["answeredBy"] = d.AnsweredBy, ["answeredAt"] = d.AnsweredAt
        };
        if (d.WithdrawReason is not null) dict["withdrawReason"] = d.WithdrawReason;
        return dict;
    }

    private static string BuildStatusMarkdown(FoldedStore store, BookingEntry? holding, List<EventTailSummary> tail)
    {
        var lines = new List<string>(32)
        {
            "# orch status",
            $"store={store.Health}",
            holding is null ? "holder=none" : $"holder={holding.Holder} booking={holding.Id}",
            "queue:"
        };
        AppendQueueLines(lines, store.Bookings);
        lines.Add("holds:");
        if (store.Holds.Count == 0) lines.Add("  (none)");
        foreach (var h in store.Holds) lines.Add($"  name={h.Name} reason={h.Reason} actor={h.Actor} since={h.Since}");

        lines.Add("dispatch inbox: 0 new");
        lines.Add("open decisions:");
        var open = store.Decisions.Where(d => d.State == "open").ToList();
        if (open.Count == 0) lines.Add("  (none)");
        foreach (var d in open) lines.Add($"  id={d.Id} question={d.Question}");

        lines.Add("last events:");
        if (tail.Count == 0) lines.Add("  (none)");
        foreach (var e in tail)
        {
            var extra = new StringBuilder();
            if (!string.IsNullOrEmpty(e.Id)) extra.Append(" id=").Append(e.Id);
            if (!string.IsNullOrEmpty(e.Name)) extra.Append(" name=").Append(e.Name);
            if (!string.IsNullOrEmpty(e.Result)) extra.Append(" result=").Append(e.Result);
            if (e.DeadPid.HasValue) extra.Append(" deadPid=").Append(e.DeadPid.Value);
            lines.Add($"  seq={e.Seq} utc={e.Utc} actor={e.Actor} cmd={e.Cmd}{extra}");
        }
        return string.Join("\r\n", lines);
    }

    private static void AppendQueueLines(List<string> lines, List<BookingEntry> bookings)
    {
        var active = bookings
            .Where(b => !DeadBookingStates.Contains(b.State))
            .OrderBy(b => b.State == "holding" ? 0 : 1)
            .ThenBy(b => b.BookSeq)
            .ToList();
        var dead = bookings
            .Where(b => DeadBookingStates.Contains(b.State))
            .OrderByDescending(b => Math.Max(b.BookSeq, Math.Max(b.ReleaseSeq ?? 0, b.CancelSeq ?? 0)))
            .ToList();

        if (active.Count == 0 && dead.Count == 0) { lines.Add("  (empty)"); return; }
        var order = 0;
        foreach (var b in active)
        {
            lines.Add($"  {++order} id={b.Id} state={b.State} owner={b.Owner} holder={b.Holder ?? "none"} kind={b.Kind} booking={b.Booking}");
        }
        if (dead.Count > 0)
        {
            lines.Add($"  released/cancelled: {dead.Count} total; newest {Math.Min(3, dead.Count)}:");
            foreach (var b in dead.Take(3))
            {
                lines.Add($"  {++order} id={b.Id} state={b.State} owner={b.Owner} holder={b.Holder ?? "none"} kind={b.Kind} booking={b.Booking}");
            }
        }
    }

    private static EventTailSummary BuildTailSummary(JsonElement el, int seq, string utc, string actor, string cmd) =>
        new(
            seq, utc, actor, cmd,
            Id: ReadNullableString(el, "id"),
            Name: ReadNullableString(el, "name"),
            Result: ReadNullableString(el, "result"),
            DeadPid: TryReadInt(el, "deadPid", out var dp) ? dp : null);

    private static void PushTail(List<EventTailSummary> tail, EventTailSummary item)
    {
        tail.Add(item);
        if (tail.Count > 10) tail.RemoveAt(0);
    }

    private static string ReadString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind != JsonValueKind.Null ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()) : "";

    private static string? ReadNullableString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind != JsonValueKind.Null ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()) : null;

    private static bool TryReadInt(JsonElement el, string prop, out int value)
    {
        value = 0;
        if (!el.TryGetProperty(prop, out var v)) return false;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out value)) return true;
        return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out value);
    }
}
