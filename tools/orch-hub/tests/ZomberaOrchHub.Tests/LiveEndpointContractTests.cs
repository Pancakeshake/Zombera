using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace ZomberaOrchHub.Tests;

public sealed class LiveEndpointContractTests
{
    [Fact]
    public async Task LiveDelta_ReturnsOnlyChangedSections_AndEmptyOnSameSeq()
    {
        await using var hub = await TestHubHost.CreateAsync();
        var usageDir = Path.Combine(hub.StateRoot, "usage");
        File.WriteAllText(Path.Combine(usageDir, "live.prev.json"),
            "{\"seq\":4,\"generatedUtc\":\"2026-11-26T01:00:00Z\",\"hashes\":{\"holds\":\"h1\",\"tokens\":\"t1\"}}");
        File.WriteAllText(Path.Combine(usageDir, "live.json"),
            "{\"seq\":5,\"generatedUtc\":\"2026-11-26T01:01:00Z\",\"hashes\":{\"holds\":\"h1\",\"tokens\":\"t2\"},\"sections\":{\"holds\":[],\"tokens\":{\"today\":42}}}");

        // Same seq -> empty changed
        var sameRes = await hub.Client.GetAsync("http://127.0.0.1:8790/api/live?since=5");
        Assert.Equal(HttpStatusCode.OK, sameRes.StatusCode);
        using (var d1 = JsonDocument.Parse(await sameRes.Content.ReadAsStringAsync()))
        {
            Assert.Equal(5, d1.RootElement.GetProperty("seq").GetInt32());
            Assert.Empty(d1.RootElement.GetProperty("changed").EnumerateObject());
        }

        // Prev seq -> only changed key ("tokens"), not unchanged ("holds")
        var diffRes = await hub.Client.GetAsync("http://127.0.0.1:8790/api/live?since=4");
        Assert.Equal(HttpStatusCode.OK, diffRes.StatusCode);
        using (var d2 = JsonDocument.Parse(await diffRes.Content.ReadAsStringAsync()))
        {
            var ch = d2.RootElement.GetProperty("changed");
            Assert.True(ch.TryGetProperty("tokens", out _));
            Assert.False(ch.TryGetProperty("holds", out _));
        }
    }

    [Fact]
    public async Task PublicHubAssets_AndPresenceHeartbeat_WorkCleanly()
    {
        await using var hub = await TestHubHost.CreateAsync();

        var health = await hub.Client.GetAsync("http://127.0.0.1:8790/hub/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Contains("ZomberaOrchHub", await health.Content.ReadAsStringAsync());

        var manifest = await hub.Client.GetAsync("http://127.0.0.1:8790/manifest.webmanifest");
        Assert.Equal(HttpStatusCode.OK, manifest.StatusCode);
        Assert.Contains("Zombera Grand Orchestrator Hub", await manifest.Content.ReadAsStringAsync());

        var clientJs = await hub.Client.GetAsync("http://127.0.0.1:8790/hub/hub-client.js");
        Assert.Equal(HttpStatusCode.OK, clientJs.StatusCode);
        var jsText = await clientJs.Content.ReadAsStringAsync();
        Assert.DoesNotContain("innerHTML", jsText);
        Assert.Contains("/api/events", jsText);

        var (cookie, csrf) = await hub.LoginLanUserAsync("192.168.1.77", "Taylor");
        using var hb = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/api/presence")
        {
            Content = JsonContent.Create(new { tab = "chat", system = "world" })
        };
        hb.Headers.Add("X-Test-Remote-Ip", "192.168.1.77");
        hb.Headers.Add("Cookie", cookie);
        hb.Headers.Add("X-Orch-Token", csrf);
        var hbRes = await hub.Client.SendAsync(hb);
        Assert.Equal(HttpStatusCode.OK, hbRes.StatusCode);
        Assert.Contains("Taylor", await hbRes.Content.ReadAsStringAsync());
    }
}
