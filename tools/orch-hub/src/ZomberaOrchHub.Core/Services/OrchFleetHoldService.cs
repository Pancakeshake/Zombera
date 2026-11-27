using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Services;

public sealed record FleetHoldExecutionResult(
    bool Ok,
    int StatusCode,
    JsonElement Body,
    JsonElement Holds,
    bool Paused,
    string KeptText);

/// <summary>
/// Fast native C# handler for dashboard fleet pause/resume actions.
/// Follows the exact orch store lock, event validation, consent (user.click),
/// and derived-file protocol of OrchStore.ps1 + OrchServeActions.ps1 in a single
/// pass (~10-30ms) instead of 6-8 sequential PowerShell store replays (~25s).
/// </summary>
public sealed partial class OrchFleetHoldService
{
    private const string DashboardActor = "user-dashboard";
    private const string PauseReason = "paused from dashboard";
    private const string PauseNote = "stops new runs; running ones finish";
    private static readonly string[] FleetHoldNames = ["bridge-launch", "blender", "commits"];
    private static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    private readonly HubOptions _options;

    public OrchFleetHoldService(HubOptions options) => _options = options;

    public Task<FleetHoldExecutionResult> ExecuteAsync(string action, CancellationToken ct)
    {
        if (action is not ("pause" or "resume"))
        {
            return Task.FromResult(BuildError(400, $"unsupported fleet hold action '{action}'"));
        }

        // Run synchronously on one thread so the OS named Mutex is acquired and released on the same thread.
        return Task.Run(() => ExecuteOnDedicatedThread(action), ct);
    }

    private FleetHoldExecutionResult ExecuteOnDedicatedThread(string action)
    {
        var root = _options.Config.StateRoot;
        using var actionMutex = TryEnterServeActionLock(root, timeoutMs: 1500);
        if (actionMutex is null)
        {
            return BuildBusyError();
        }

        try
        {
            return ExecuteUnderStoreLock(root, action);
        }
        finally
        {
            try { actionMutex.ReleaseMutex(); } catch { }
        }
    }

    private static FleetHoldExecutionResult ExecuteUnderStoreLock(string root, string action)
    {
        if (!StoreFileLock.TryAcquire(root, out var fileLock, out var lockError))
        {
            return BuildError(500, lockError);
        }

        try
        {
            var store = ReadAndFoldStore(root);
            if (!string.Equals(store.Health, "ok", StringComparison.Ordinal))
            {
                return BuildError(500, $"store={store.Health}: writes refused");
            }

            var newLines = new List<string>(8);
            var tail = store.TailEvents;
            if (fileLock.TakeoverPid > 0)
            {
                AppendTakeoverEvent(store, fileLock.TakeoverPid, newLines, tail);
            }

            return action == "pause"
                ? ApplyPauseBatch(root, store, newLines, tail)
                : ApplyResumeBatch(root, store, newLines, tail);
        }
        catch (Exception ex)
        {
            var msg = ex.Message.Length > 240 ? ex.Message[..240] : ex.Message;
            return BuildError(500, msg);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private static FleetHoldExecutionResult ApplyPauseBatch(
        string root,
        FoldedStore store,
        List<string> newLines,
        List<EventTailSummary> tail)
    {
        var clickSeq = AppendUserClick(store, "Pause all", "pause", newLines, tail);
        var set = new List<string>(FleetHoldNames.Length);
        var already = new List<string>(FleetHoldNames.Length);

        foreach (var name in FleetHoldNames)
        {
            if (store.Holds.Any(h => string.Equals(h.Name, name, StringComparison.Ordinal)))
            {
                already.Add(name);
                continue;
            }

            var seq = ++store.LastSeq;
            var utc = UtcNowIso();
            newLines.Add(JsonSerializer.Serialize(new
            {
                seq,
                utc,
                actor = DashboardActor,
                cmd = "hold.set",
                name,
                reason = PauseReason
            }, CompactJson));

            store.Holds.Add(new HoldEntry(name, PauseReason, DashboardActor, utc, seq));
            PushTail(tail, new EventTailSummary(seq, utc, DashboardActor, "hold.set", Name: name));
            set.Add(name);
        }

        CommitEventsAndDerived(root, store, newLines, tail);
        var holdsEl = SerializeHoldsElement(store.Holds);
        var bodyEl = SerializeElement(new
        {
            ok = true,
            action = "pause",
            actor = DashboardActor,
            set,
            already,
            clickSeq,
            holds = holdsEl,
            note = PauseNote
        });

        return new FleetHoldExecutionResult(true, 200, bodyEl, holdsEl, store.Holds.Count > 0, "");
    }

    private static FleetHoldExecutionResult ApplyResumeBatch(
        string root,
        FoldedStore store,
        List<string> newLines,
        List<EventTailSummary> tail)
    {
        var clickSeq = AppendUserClick(store, "Resume", "resume", newLines, tail);
        var cleared = new List<string>();
        var kept = new List<object>();
        var keptParts = new List<string>();
        var remaining = new List<HoldEntry>();

        foreach (var hold in store.Holds)
        {
            if (string.Equals(hold.Actor, DashboardActor, StringComparison.Ordinal))
            {
                var seq = ++store.LastSeq;
                var utc = UtcNowIso();
                newLines.Add(JsonSerializer.Serialize(new
                {
                    seq,
                    utc,
                    actor = DashboardActor,
                    cmd = "hold.clear",
                    name = hold.Name,
                    userSeq = clickSeq
                }, CompactJson));

                PushTail(tail, new EventTailSummary(seq, utc, DashboardActor, "hold.clear", Name: hold.Name));
                cleared.Add(hold.Name);
            }
            else
            {
                remaining.Add(hold);
                kept.Add(new { name = hold.Name, actor = hold.Actor, reason = hold.Reason });
                keptParts.Add($"{hold.Name} (set by {hold.Actor})");
            }
        }

        store.Holds = remaining;
        CommitEventsAndDerived(root, store, newLines, tail);

        var keptText = string.Join(", ", keptParts);
        var holdsEl = SerializeHoldsElement(store.Holds);
        var bodyEl = SerializeElement(new
        {
            ok = true,
            action = "resume",
            actor = DashboardActor,
            clickSeq,
            cleared,
            kept,
            keptText,
            holds = holdsEl
        });

        return new FleetHoldExecutionResult(true, 200, bodyEl, holdsEl, store.Holds.Count > 0, keptText);
    }

    private static void AppendTakeoverEvent(
        FoldedStore store,
        int deadPid,
        List<string> newLines,
        List<EventTailSummary> tail)
    {
        var seq = ++store.LastSeq;
        var utc = UtcNowIso();
        newLines.Add(JsonSerializer.Serialize(new
        {
            seq,
            utc,
            actor = DashboardActor,
            cmd = "store.lock-takeover",
            deadPid
        }, CompactJson));
        PushTail(tail, new EventTailSummary(seq, utc, DashboardActor, "store.lock-takeover", DeadPid: deadPid));
    }

    private static int AppendUserClick(
        FoldedStore store,
        string words,
        string action,
        List<string> newLines,
        List<EventTailSummary> tail)
    {
        var seq = ++store.LastSeq;
        var utc = UtcNowIso();
        newLines.Add(JsonSerializer.Serialize(new
        {
            seq,
            utc,
            actor = DashboardActor,
            cmd = "user.click",
            words,
            action
        }, CompactJson));
        PushTail(tail, new EventTailSummary(seq, utc, DashboardActor, "user.click"));
        return seq;
    }

    private static Mutex? TryEnterServeActionLock(string root, int timeoutMs)
    {
        var hash = Sha256Prefix24(root.ToLowerInvariant());
        var mutex = new Mutex(false, "Local\\OrchServeAction-" + hash);
        var acquired = false;
        try { acquired = mutex.WaitOne(timeoutMs); }
        catch (AbandonedMutexException) { acquired = true; }

        if (acquired) return mutex;
        mutex.Dispose();
        return null;
    }

    private static string Sha256Prefix24(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..24];

    private static string UtcNowIso() =>
        DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonElement SerializeHoldsElement(List<HoldEntry> holds)
    {
        var list = holds.Select(h => new
        {
            name = h.Name,
            reason = h.Reason,
            actor = h.Actor,
            since = h.Since,
            setSeq = h.SetSeq
        }).ToArray();
        return SerializeElement(list);
    }

    private static JsonElement SerializeElement(object value)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(value, CompactJson));
        return doc.RootElement.Clone();
    }

    private static FleetHoldExecutionResult BuildBusyError()
    {
        var body = SerializeElement(new
        {
            ok = false,
            error = "action busy: refresh collector is running",
            retry = true
        });
        var emptyHolds = SerializeElement(Array.Empty<object>());
        return new FleetHoldExecutionResult(false, 409, body, emptyHolds, false, "");
    }

    private static FleetHoldExecutionResult BuildError(int statusCode, string message)
    {
        var body = SerializeElement(new { ok = false, error = message });
        var emptyHolds = SerializeElement(Array.Empty<object>());
        return new FleetHoldExecutionResult(false, statusCode, body, emptyHolds, false, "");
    }
}
