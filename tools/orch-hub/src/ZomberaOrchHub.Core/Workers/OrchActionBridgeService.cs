using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZomberaOrchHub.Security;

namespace ZomberaOrchHub.Workers;

public sealed record BridgeResponse(bool Ok, int StatusCode, JsonElement Body);

public interface IOrchActionBridge
{
    Task<BridgeResponse> InvokeActionAsync(string action, JsonNode? body, string actorDisplayName, CancellationToken ct);
    Task<BridgeResponse> InvokeQueryAsync(string query, object? body, CancellationToken ct);
}

public sealed class OrchActionBridgeService : IOrchActionBridge, IDisposable
{
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };

    private readonly HubOptions _options;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _proc;
    private bool _disposed;

    public OrchActionBridgeService(HubOptions options)
    {
        _options = options;
        if (!_options.DisableActionWorker)
        {
            _ = Task.Run(WarmUpWorkerAsync);
        }
    }

    private async Task WarmUpWorkerAsync()
    {
        if (_disposed) return;
        await _gate.WaitAsync();
        try
        {
            if (!_disposed && _proc is not { HasExited: false })
            {
                await EnsureWorkerStartedAsync(CancellationToken.None);
            }
        }
        catch { /* lazy retry on first real request */ }
        finally { _gate.Release(); }
    }

    public async Task<BridgeResponse> InvokeActionAsync(string action, JsonNode? body, string actorDisplayName, CancellationToken ct)
    {
        var cloned = body?.DeepClone() as JsonObject ?? new JsonObject();
        StampActorIfApplicable(action, cloned, actorDisplayName);
        var req = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString("N")[..12],
            ["kind"] = "action",
            ["action"] = action,
            ["actor"] = actorDisplayName,
            ["body"] = cloned
        };
        return await SendToWorkerAsync(req.ToJsonString(CompactJson), ct);
    }

    public async Task<BridgeResponse> InvokeQueryAsync(string query, object? body, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid().ToString("N")[..12],
            kind = "query",
            query,
            body
        }, CompactJson);
        return await SendToWorkerAsync(payload, ct);
    }

    private async Task<BridgeResponse> SendToWorkerAsync(string requestLine, CancellationToken ct)
    {
        if (_options.DisableActionWorker)
        {
            return ErrorResponse(503, "action worker disabled in test mode");
        }

        await _gate.WaitAsync(ct);
        try
        {
            var proc = await EnsureWorkerStartedAsync(ct);
            await proc.StandardInput.WriteLineAsync(requestLine.AsMemory(), ct);
            await proc.StandardInput.FlushAsync(ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(ActionTimeout);

            var line = await proc.StandardOutput.ReadLineAsync(timeoutCts.Token);
            if (line is null)
            {
                KillWorkerLocked();
                return ErrorResponse(502, "action worker exited unexpectedly");
            }

            return ParseWorkerLine(line);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            KillWorkerLocked();
            return ErrorResponse(504, "action worker timed out after 30s");
        }
        catch (Exception ex)
        {
            KillWorkerLocked();
            return ErrorResponse(500, "action bridge error: " + ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Process> EnsureWorkerStartedAsync(CancellationToken ct)
    {
        if (_proc is { HasExited: false }) return _proc;

        KillWorkerLocked();
        var workerScript = Path.Combine(_options.Config.RepoRoot, "scripts", "orch", "OrchActionWorker.ps1");
        if (!File.Exists(workerScript))
        {
            throw new FileNotFoundException("OrchActionWorker.ps1 not found.", workerScript);
        }

        var psTemp = @"A:\ZomberaTemp\ps-temp";
        Directory.CreateDirectory(psTemp);

        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{workerScript}\" -StateRoot \"{_options.Config.StateRoot}\"",
            WorkingDirectory = Path.Combine(_options.Config.RepoRoot, "scripts", "orch"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        psi.Environment["TEMP"] = psTemp;
        psi.Environment["TMP"] = psTemp;

        var proc = new Process { StartInfo = psi };
        proc.Start();
        proc.ErrorDataReceived += (_, _) => { /* drain stderr so child never deadlocks */ };
        proc.BeginErrorReadLine();

        using var readyCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        readyCts.CancelAfter(TimeSpan.FromSeconds(25));
        var isReady = false;
        for (var i = 0; i < 20; i++)
        {
            var readyLine = await proc.StandardOutput.ReadLineAsync(readyCts.Token);
            if (readyLine is null) break;
            if (readyLine.TrimStart().StartsWith('{') && readyLine.Contains("\"ready\":true", StringComparison.Ordinal))
            {
                isReady = true;
                break;
            }
        }
        if (!isReady)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            proc.Dispose();
            throw new InvalidOperationException("OrchActionWorker failed startup handshake.");
        }

        _proc = proc;
        return proc;
    }

    private static void StampActorIfApplicable(string action, JsonObject body, string actorDisplayName)
    {
        if (string.IsNullOrWhiteSpace(actorDisplayName)) return;
        if (action is "chat-send" or "dispatch" or "dispatch-send")
        {
            var text = body["text"]?.GetValue<string>() ?? "";
            var tag = $"[{actorDisplayName}] ";
            if (!string.IsNullOrWhiteSpace(text) && !text.StartsWith(tag, StringComparison.Ordinal))
            {
                body["text"] = tag + text;
            }
        }
    }

    private static BridgeResponse ParseWorkerLine(string line)
    {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        var ok = root.TryGetProperty("ok", out var oProp) && oProp.GetBoolean();
        var status = root.TryGetProperty("status", out var sProp) ? sProp.GetInt32() : (ok ? 200 : 500);
        var body = root.TryGetProperty("body", out var bProp) ? bProp.Clone() : root.Clone();
        return new BridgeResponse(ok, status, body);
    }

    private static BridgeResponse ErrorResponse(int status, string message)
    {
        var json = JsonSerializer.Serialize(new { ok = false, error = message });
        using var doc = JsonDocument.Parse(json);
        return new BridgeResponse(false, status, doc.RootElement.Clone());
    }

    private void KillWorkerLocked()
    {
        if (_proc is null) return;
        try { if (!_proc.HasExited) _proc.Kill(entireProcessTree: true); } catch { }
        try { _proc.Dispose(); } catch { }
        _proc = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        KillWorkerLocked();
        _gate.Dispose();
    }
}
