using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class OrchFleetHoldTests
{
    [Fact]
    public async Task PauseAndResume_AppendsValidEvents_PreservesNonDashboardHolds_AndUpdatesDerivedFiles()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "orch-hold-test-" + Guid.NewGuid().ToString("N")[..10]);
        var stateRoot = Path.Combine(tempRoot, "artifacts", "orch");
        Directory.CreateDirectory(Path.Combine(stateRoot, "usage"));
        try
        {
            // Seed a non-dashboard hold ("editor" by cody) and an existing booking
            var seedLines = new[]
            {
                "{\"seq\":1,\"utc\":\"2026-11-27T01:00:00.000Z\",\"actor\":\"wb-chat\",\"cmd\":\"queue.book\",\"id\":\"b-1\",\"owner\":\"wb\",\"kind\":\"editor\",\"booking\":\"plan.md\",\"note\":null}",
                "{\"seq\":2,\"utc\":\"2026-11-27T01:01:00.000Z\",\"actor\":\"cody\",\"cmd\":\"hold.set\",\"name\":\"editor\",\"reason\":\"manual unity work\"}"
            };
            File.WriteAllText(Path.Combine(stateRoot, "events.jsonl"), string.Join("\n", seedLines) + "\n");

            var options = HubOptions.LoadOrCreate(tempRoot, stateRoot, portOverride: 8790, lanOverride: false, httpsOverride: false);
            var svc = new OrchFleetHoldService(options);

            // 1. Pause fleet -> sets bridge-launch, blender, commits while keeping editor
            var pause = await svc.ExecuteAsync("pause", CancellationToken.None);
            Assert.True(pause.Ok);
            Assert.Equal(200, pause.StatusCode);
            Assert.True(pause.Paused);
            Assert.Equal(3, pause.Body.GetProperty("clickSeq").GetInt32());
            Assert.Equal(3, pause.Body.GetProperty("set").GetArrayLength());
            Assert.Equal(0, pause.Body.GetProperty("already").GetArrayLength());
            Assert.Equal(4, pause.Holds.GetArrayLength());

            // 2. Second Pause -> idempotent, all 3 in "already", no duplicate holds
            var pause2 = await svc.ExecuteAsync("pause", CancellationToken.None);
            Assert.True(pause2.Ok);
            Assert.Equal(0, pause2.Body.GetProperty("set").GetArrayLength());
            Assert.Equal(3, pause2.Body.GetProperty("already").GetArrayLength());
            Assert.Equal(4, pause2.Holds.GetArrayLength());

            // 3. Resume -> clears ONLY user-dashboard holds, preserves "editor (set by cody)"
            var resume = await svc.ExecuteAsync("resume", CancellationToken.None);
            Assert.True(resume.Ok);
            Assert.Equal(200, resume.StatusCode);
            Assert.True(resume.Paused); // editor is still held
            Assert.Equal(3, resume.Body.GetProperty("cleared").GetArrayLength());
            Assert.Equal("editor (set by cody)", resume.KeptText);
            Assert.Single(resume.Holds.EnumerateArray());
            Assert.Equal("editor", resume.Holds[0].GetProperty("name").GetString());

            // Verify events.jsonl seq continuity and hold.clear userSeq consent
            var eventLines = File.ReadAllLines(Path.Combine(stateRoot, "events.jsonl"));
            Assert.Equal(11, eventLines.Length);
            var resumeClickSeq = resume.Body.GetProperty("clickSeq").GetInt32();
            for (var i = 0; i < eventLines.Length; i++)
            {
                using var doc = JsonDocument.Parse(eventLines[i]);
                Assert.Equal(i + 1, doc.RootElement.GetProperty("seq").GetInt32());
                if (doc.RootElement.GetProperty("cmd").GetString() == "hold.clear")
                {
                    Assert.Equal(resumeClickSeq, doc.RootElement.GetProperty("userSeq").GetInt32());
                }
            }

            // Verify derived state.json & STATUS.md were updated cleanly and .lock released
            Assert.False(File.Exists(Path.Combine(stateRoot, ".lock")));
            using var stateDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(stateRoot, "state.json")));
            Assert.Equal(11, stateDoc.RootElement.GetProperty("lastSeq").GetInt32());
            Assert.Single(stateDoc.RootElement.GetProperty("holds").EnumerateArray());
            Assert.Single(stateDoc.RootElement.GetProperty("bookings").EnumerateArray());
            Assert.Contains("name=editor reason=manual unity work actor=cody", File.ReadAllText(Path.Combine(stateRoot, "STATUS.md")));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task CorruptStore_RefusesWritesWithoutMutatingLog()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "orch-hold-corrupt-" + Guid.NewGuid().ToString("N")[..10]);
        var stateRoot = Path.Combine(tempRoot, "artifacts", "orch");
        Directory.CreateDirectory(stateRoot);
        try
        {
            var raw = "{\"seq\":1,\"utc\":\"2026-11-27T01:00:00.000Z\",\"actor\":\"a\",\"cmd\":\"log\",\"text\":\"ok\"}\n{broken json\n";
            var logPath = Path.Combine(stateRoot, "events.jsonl");
            File.WriteAllText(logPath, raw);

            var options = HubOptions.LoadOrCreate(tempRoot, stateRoot, portOverride: 8790, lanOverride: false, httpsOverride: false);
            var svc = new OrchFleetHoldService(options);

            var res = await svc.ExecuteAsync("pause", CancellationToken.None);
            Assert.False(res.Ok);
            Assert.Equal(500, res.StatusCode);
            Assert.Contains("writes refused", res.Body.GetProperty("error").GetString());
            Assert.Equal(raw, File.ReadAllText(logPath));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void LiveHoldsOverride_OverlaysServeStateLiveDeltaAndHtmlUntilDiskCatchesUp()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "orch-hold-cache-" + Guid.NewGuid().ToString("N")[..10]);
        var stateRoot = Path.Combine(tempRoot, "artifacts", "orch");
        var usageDir = Path.Combine(stateRoot, "usage");
        Directory.CreateDirectory(usageDir);
        try
        {
            File.WriteAllText(Path.Combine(usageDir, "index.html"), "<html><head></head><body>ok</body></html>");
            File.WriteAllText(Path.Combine(usageDir, "serve-state.json"), "{\"paused\":false,\"pausedNames\":[],\"holds\":[]}");
            File.WriteAllText(Path.Combine(usageDir, "live.json"),
                "{\"seq\":9,\"generatedUtc\":\"2026-11-27T01:00:00Z\",\"hashes\":{\"holds\":\"h1\"},\"sections\":{\"holds\":[]}}");

            var options = HubOptions.LoadOrCreate(tempRoot, stateRoot, portOverride: 8790, lanOverride: false, httpsOverride: false);
            var broadcaster = new HubEventBroadcaster();
            using var cache = new OrchFileCacheService(options, broadcaster);

            using var holdsDoc = JsonDocument.Parse("[{\"name\":\"bridge-launch\",\"actor\":\"user-dashboard\",\"reason\":\"paused from dashboard\"}]");
            cache.SetLiveHoldsOverride(holdsDoc.RootElement, DateTime.UtcNow.AddSeconds(5));

            // 1. serve-state reflects immediate paused state
            var serve = cache.ReadServeStateWithLiveHolds();
            Assert.NotNull(serve);
            using (var sd = JsonDocument.Parse(serve!.Content))
            {
                Assert.True(sd.RootElement.GetProperty("paused").GetBoolean());
                Assert.Single(sd.RootElement.GetProperty("holds").EnumerateArray());
            }

            // 2. /api/live?since=9 returns holds delta even when seq unchanged
            var deltaJson = JsonSerializer.Serialize(cache.BuildLiveDelta(9));
            using (var dd = JsonDocument.Parse(deltaJson))
            {
                var holds = dd.RootElement.GetProperty("changed").GetProperty("holds");
                Assert.Single(holds.EnumerateArray());
            }

            // 3. Rendered HTML injects window.__ORCH_LIVE_HOLDS__ for instant F5 reload parity
            var session = new HubSessionIdentity("host", "Cody", "abcdef1234567890", true, "127.0.0.1", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var (html, _) = cache.RenderPageHtml(session, 8790);
            Assert.Contains("window.__ORCH_LIVE_HOLDS__=", html);
            Assert.Contains("bridge-launch", html);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
