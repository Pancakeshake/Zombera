using System.Diagnostics;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Workers;

public sealed class CollectorSupervisorService : BackgroundService
{
    private static readonly TimeSpan IdleSleepAfter = TimeSpan.FromMinutes(5);
    private readonly HubOptions _options;
    private readonly PresenceAndLockService _presence;
    private readonly ClaudeSessionReaderService _claudeSessions;
    private readonly HubEventBroadcaster _broadcaster;

    private Process? _refreshWorker;
    private Process? _codexWorker;
    private Process? _highlightsWorker;
    private DateTime _nextCodexUtc = DateTime.MinValue;
    private DateTime _nextHighlightsUtc = DateTime.MinValue;
    private string _lastSessionSignature = string.Empty;

    public CollectorSupervisorService(
        HubOptions options,
        PresenceAndLockService presence,
        ClaudeSessionReaderService claudeSessions,
        HubEventBroadcaster broadcaster)
    {
        _options = options;
        _presence = presence;
        _claudeSessions = claudeSessions;
        _broadcaster = broadcaster;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.DisableCollectors) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var active = IsAnyoneActive();
                if (active)
                {
                    EnsureCollectorsRunning();
                    CheckLiveClaudeSessionsDelta();
                }
                else
                {
                    StopProcess(ref _refreshWorker);
                }
            }
            catch { /* supervisor stays resilient */ }

            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        StopProcess(ref _refreshWorker);
        StopProcess(ref _codexWorker);
        StopProcess(ref _highlightsWorker);
        return base.StopAsync(cancellationToken);
    }

    private bool IsAnyoneActive() =>
        _broadcaster.SubscriberCount > 0
        || (DateTimeOffset.UtcNow - _presence.LastClientActivityUtc) < IdleSleepAfter;

    private void EnsureCollectorsRunning()
    {
        var orchScript = Path.Combine(_options.Config.RepoRoot, "scripts", "orch", "orch.ps1");
        if (!File.Exists(orchScript)) return;

        if (!IsRunning(_refreshWorker))
        {
            _refreshWorker = StartCollector(
                orchScript,
                $"serve -RefreshOnly true -StateRoot \"{_options.Config.StateRoot}\" -ParentPid {Environment.ProcessId} -LoopSeconds 15");
        }

        var now = DateTime.UtcNow;
        if (!IsRunning(_codexWorker) && now >= _nextCodexUtc)
        {
            _codexWorker = StartCollector(orchScript, $"serve -CodexRefreshOnly true -StateRoot \"{_options.Config.StateRoot}\"");
            _nextCodexUtc = now.AddSeconds(45);
        }

        if (!IsRunning(_highlightsWorker) && now >= _nextHighlightsUtc)
        {
            _highlightsWorker = StartCollector(orchScript, $"serve -HighlightsRefreshOnly true -StateRoot \"{_options.Config.StateRoot}\"");
            _nextHighlightsUtc = now.AddMinutes(5);
        }
    }

    private void CheckLiveClaudeSessionsDelta()
    {
        if (_broadcaster.SubscriberCount == 0) return;
        var sessions = _claudeSessions.GetLiveSessions(8, 45, 4);
        var sig = string.Join('|', sessions.Select(s => $"{s.Id}:{s.LastUtc}:{s.Checklist.Count}:{s.ActiveSubagents}"));
        if (sig != _lastSessionSignature)
        {
            _lastSessionSignature = sig;
            _broadcaster.Publish("sessions-changed", new { count = sessions.Count });
        }
    }

    private Process? StartCollector(string orchScript, string orchArgs)
    {
        try
        {
            var psTemp = @"A:\ZomberaTemp\ps-temp";
            Directory.CreateDirectory(psTemp);
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{orchScript}\" {orchArgs}",
                WorkingDirectory = Path.GetDirectoryName(orchScript)!,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment["TEMP"] = psTemp;
            psi.Environment["TMP"] = psTemp;
            return Process.Start(psi);
        }
        catch { return null; }
    }

    private static bool IsRunning(Process? p)
    {
        if (p is null) return false;
        try { return !p.HasExited; } catch { return false; }
    }

    private static void StopProcess(ref Process? p)
    {
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
        try { p.Dispose(); } catch { }
        p = null;
    }
}
