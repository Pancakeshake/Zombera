using System.Text.Json;
using NUnit.Framework;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace OrchMutation.OrchCore.Tests;

[TestFixture]
public sealed class PresenceAndLockTests
{
    private string _tempDir = "";

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "orch-mut-lock-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private (PresenceAndLockService Svc, HubEventBroadcaster Broadcaster, string StateRoot) CreateService()
    {
        var stateRoot = Path.Combine(_tempDir, "state");
        Directory.CreateDirectory(stateRoot);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: _tempDir, stateRootOverride: stateRoot);
        var reader = new OrchThreadReaderService(opts);
        var broadcaster = new HubEventBroadcaster();
        return (new PresenceAndLockService(reader, broadcaster), broadcaster, stateRoot);
    }

    [Test]
    public async Task HeartbeatAndRemoveUser_UpdatesActivityOrdersHostFirstAndPublishesPayloads()
    {
        var (svc, broadcaster, _) = CreateService();
        var t0 = svc.LastClientActivityUtc;
        await Task.Delay(15);

        var (subId, reader) = broadcaster.Subscribe();
        try
        {
            var guestZ = new HubSessionIdentity("u-z", "Zoe", "c1", false, "10.0.0.2", 1);
            var guestA = new HubSessionIdentity("u-a", "alice", "c2", false, "10.0.0.3", 1);
            var host = new HubSessionIdentity("host", "Cody", "c0", true, "127.0.0.1", 1);

            var s1 = svc.Heartbeat(guestZ, "  ", null);
            Assert.That(svc.LastClientActivityUtc, Is.GreaterThan(t0));
            Assert.That(s1.Count, Is.EqualTo(1));
            Assert.That(s1[0].ActiveTab, Is.EqualTo("chat"));
            Assert.That(s1[0].ActiveSystem, Is.EqualTo("all"));
            Assert.That(broadcaster.Sequence, Is.EqualTo(1));
            Assert.That(reader.TryRead(out var ev1), Is.True);
            Assert.That(ev1!.EventName, Is.EqualTo("presence-updated"));

            // Repeat heartbeat trims fields and does NOT broadcast again
            var s1b = svc.Heartbeat(guestZ, " world ", " roads ");
            Assert.That(s1b[0].ActiveTab, Is.EqualTo("world"));
            Assert.That(s1b[0].ActiveSystem, Is.EqualTo("roads"));
            Assert.That(broadcaster.Sequence, Is.EqualTo(1));

            svc.Heartbeat(guestA, "chat", "all");
            var s3 = svc.Heartbeat(host, "chat", "all");
            Assert.That(s3.Select(u => u.UserId).ToArray(), Is.EqualTo(new[] { "host", "u-a", "u-z" }));
            Assert.That(broadcaster.Sequence, Is.EqualTo(3));
            while (reader.TryRead(out _)) { }

            // RemoveUser broadcasts updated count; unknown user does not
            svc.RemoveUser("unknown");
            Assert.That(broadcaster.Sequence, Is.EqualTo(3));
            svc.RemoveUser("u-z");
            Assert.That(broadcaster.Sequence, Is.EqualTo(4));
            Assert.That(reader.TryRead(out var evRem), Is.True);
            Assert.That(evRem!.EventName, Is.EqualTo("presence-updated"));
            var remJson = JsonSerializer.Serialize(evRem.Payload);
            Assert.That(remJson, Does.Contain("\"count\":2"));
        }
        finally { broadcaster.Unsubscribe(subId); }
    }

    [Test]
    public async Task TryAcquireDecisionAsync_SerializesConcurrencyReleasesOnRejectAndBroadcastsResolved()
    {
        var (svc, broadcaster, stateRoot) = CreateService();
        File.WriteAllText(Path.Combine(stateRoot, "state.json"),
            @"{""decisions"":[{""id"":""dec-open"",""state"":""open""},{""id"":""dec-closed"",""state"":""answered""},{""id"":""dec-null"",""state"":null}]}");

        // 1. Closed in store -> rejected, gate released so immediate retry does NOT deadlock!
        var closed1 = await svc.TryAcquireDecisionAsync("dec-closed", CancellationToken.None);
        Assert.That(closed1.Acquired, Is.False);
        Assert.That(closed1.Conflict!.Action, Is.EqualTo("answered"));
        Assert.That(closed1.Conflict.ResolvedBy, Is.EqualTo("another teammate"));

        using var cts = new CancellationTokenSource(1000);
        var closed2 = await svc.TryAcquireDecisionAsync("dec-closed", cts.Token);
        Assert.That(closed2.Acquired, Is.False);
        Assert.That(closed2.Conflict!.Action, Is.EqualTo("answered"));

        // Null state in store falls back to "closed"
        var nullState = await svc.TryAcquireDecisionAsync("dec-null", cts.Token);
        Assert.That(nullState.Acquired, Is.False);
        Assert.That(nullState.Conflict!.Action, Is.EqualTo("closed"));

        // 2. Open decision acquired; second concurrent waiter blocks until lease released, then sees conflict and releases gate!
        var first = await svc.TryAcquireDecisionAsync("dec-open", cts.Token);
        Assert.That(first.Acquired, Is.True);
        Assert.That(first.Lease, Is.Not.Null);

        var secondTask = svc.TryAcquireDecisionAsync("dec-open", cts.Token);
        await Task.Delay(25);
        Assert.That(secondTask.IsCompleted, Is.False);

        var (subId, reader) = broadcaster.Subscribe();
        try
        {
            svc.MarkDecisionResolved("dec-open", "approve", "Cody");
            first.Lease!.Dispose();
            first.Lease.Dispose(); // Idempotent double-dispose must NOT release twice!

            var second = await secondTask;
            Assert.That(second.Acquired, Is.False);
            Assert.That(second.Conflict!.Action, Is.EqualTo("approve"));
            Assert.That(second.Conflict.ResolvedBy, Is.EqualTo("Cody"));

            // Third attempt proves second released gate properly!
            var third = await svc.TryAcquireDecisionAsync("dec-open", cts.Token);
            Assert.That(third.Acquired, Is.False);

            Assert.That(reader.TryRead(out var msg), Is.True);
            Assert.That(msg!.EventName, Is.EqualTo("decision-updated"));
            var json = JsonSerializer.Serialize(msg.Payload);
            Assert.That(json, Does.Contain("\"id\":\"dec-open\""));
            Assert.That(json, Does.Contain("\"action\":\"approve\""));
            Assert.That(json, Does.Contain("\"actor\":\"Cody\""));
            Assert.That(json, Does.Match("\"utc\":\"\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}Z\""));
        }
        finally { broadcaster.Unsubscribe(subId); }
    }
}
