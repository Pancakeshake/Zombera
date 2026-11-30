using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class AntigravityQuotaTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly AntigravityQuotaService _svc;

    public AntigravityQuotaTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-agy-quota-" + Guid.NewGuid().ToString("N")[..10]);
        var repo = Path.Combine(_tempRoot, "repo");
        var state = Path.Combine(_tempRoot, "state");
        Directory.CreateDirectory(Path.Combine(state, "usage"));
        File.WriteAllText(Path.Combine(state, "usage", "antigravity-usage.json"), """
        {"available":true,"window5h":{"quotaUnits":12.5,"rollsOffUtc":"2026-11-26T08:00:00Z"},"week":{"quotaUnits":25.0}}
        """);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: state);
        _svc = new AntigravityQuotaService(opts);
    }

    [Fact]
    public async Task SaveSync_ValidatesCalibratesAndPersistsAnchor()
    {
        var (bad1, _) = await _svc.SaveSyncAsync(new AntigravityQuotaSaveRequest(null, null, null, null), "Cody", CancellationToken.None);
        Assert.Equal(400, bad1);

        var (bad2, _) = await _svc.SaveSyncAsync(new AntigravityQuotaSaveRequest(120, 50, null, null), "Cody", CancellationToken.None);
        Assert.Equal(400, bad2);

        var (okCode, body) = await _svc.SaveSyncAsync(new AntigravityQuotaSaveRequest(75, 50, null, null), "Cody", CancellationToken.None);
        Assert.Equal(200, okCode);
        Assert.True(File.Exists(_svc.AnchorPath));

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        Assert.Equal("75% 5h · 50% wk", doc.RootElement.GetProperty("chipValue").GetString());
        Assert.Equal("ok", doc.RootElement.GetProperty("quotaLevel").GetString());

        using var anchor = JsonDocument.Parse(File.ReadAllText(_svc.AnchorPath));
        // 12.5 units / 25% used = 0.5 unitsPerPct for 5h; 25.0 / 50% = 0.5 for weekly
        Assert.Equal(0.5, anchor.RootElement.GetProperty("window5h").GetProperty("unitsPerPct").GetDouble(), 3);
        Assert.Equal(0.5, anchor.RootElement.GetProperty("weekly").GetProperty("unitsPerPct").GetDouble(), 3);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
