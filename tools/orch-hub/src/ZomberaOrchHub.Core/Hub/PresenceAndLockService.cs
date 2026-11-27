using System.Collections.Concurrent;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Hub;

public sealed record TeammatePresence(
    string UserId,
    string DisplayName,
    bool IsHost,
    string RemoteIp,
    string ActiveTab,
    string ActiveSystem,
    DateTimeOffset LastSeenUtc);

public sealed record DecisionResolutionRecord(
    string DecisionId,
    string Action,
    string ResolvedBy,
    DateTimeOffset ResolvedUtc);

public sealed class PresenceAndLockService
{
    private static readonly TimeSpan PresenceTtl = TimeSpan.FromSeconds(45);
    private readonly ConcurrentDictionary<string, TeammatePresence> _online = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _decisionGates = new();
    private readonly ConcurrentDictionary<string, DecisionResolutionRecord> _recentResolutions = new();
    private readonly OrchThreadReaderService _threadReader;
    private readonly HubEventBroadcaster _broadcaster;

    public PresenceAndLockService(OrchThreadReaderService threadReader, HubEventBroadcaster broadcaster)
    {
        _threadReader = threadReader;
        _broadcaster = broadcaster;
    }

    public DateTimeOffset LastClientActivityUtc { get; private set; } = DateTimeOffset.UtcNow;

    public void TouchActivity() => LastClientActivityUtc = DateTimeOffset.UtcNow;

    public IReadOnlyList<TeammatePresence> Heartbeat(HubSessionIdentity session, string? tab, string? system)
    {
        TouchActivity();
        var cleanTab = string.IsNullOrWhiteSpace(tab) ? "chat" : tab.Trim();
        var cleanSys = string.IsNullOrWhiteSpace(system) ? "all" : system.Trim();
        var changed = !_online.ContainsKey(session.UserId);

        _online[session.UserId] = new TeammatePresence(
            session.UserId, session.DisplayName, session.IsHost, session.RemoteIp,
            cleanTab, cleanSys, DateTimeOffset.UtcNow);

        var snapshot = GetOnlineTeammates();
        if (changed)
        {
            _broadcaster.Publish("presence-updated", new { count = snapshot.Count, users = snapshot });
        }
        return snapshot;
    }

    public void RemoveUser(string userId)
    {
        if (_online.TryRemove(userId, out _))
        {
            var snapshot = GetOnlineTeammates();
            _broadcaster.Publish("presence-updated", new { count = snapshot.Count, users = snapshot });
        }
    }

    public IReadOnlyList<TeammatePresence> GetOnlineTeammates()
    {
        var cutoff = DateTimeOffset.UtcNow - PresenceTtl;
        foreach (var kvp in _online)
        {
            if (kvp.Value.LastSeenUtc < cutoff) _online.TryRemove(kvp.Key, out _);
        }
        return _online.Values
            .OrderByDescending(u => u.IsHost)
            .ThenBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<(bool Acquired, DecisionResolutionRecord? Conflict, IDisposable? Lease)> TryAcquireDecisionAsync(
        string decisionId, CancellationToken ct)
    {
        var gate = _decisionGates.GetOrAdd(decisionId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);

        if (_recentResolutions.TryGetValue(decisionId, out var prev))
        {
            gate.Release();
            return (false, prev, null);
        }

        if (!_threadReader.IsDecisionOpenInStore(decisionId, out var state))
        {
            var rec = new DecisionResolutionRecord(decisionId, state ?? "closed", "another teammate", DateTimeOffset.UtcNow);
            _recentResolutions[decisionId] = rec;
            gate.Release();
            return (false, rec, null);
        }

        return (true, null, new SemaphoreLease(gate));
    }

    public void MarkDecisionResolved(string decisionId, string action, string resolvedBy)
    {
        var rec = new DecisionResolutionRecord(decisionId, action, resolvedBy, DateTimeOffset.UtcNow);
        _recentResolutions[decisionId] = rec;
        _broadcaster.Publish("decision-updated", new
        {
            id = decisionId,
            action,
            actor = resolvedBy,
            utc = rec.ResolvedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ")
        });
    }

    private sealed class SemaphoreLease(SemaphoreSlim gate) : IDisposable
    {
        private int _released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) gate.Release();
        }
    }
}
