using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace OrchMutation.OrchCore.Tests;

[TestFixture]
public sealed class OrchFleetHoldTests
{
    private string _tempDir = "";

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "orch-mut-hold-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private HubOptions CreateOptions()
    {
        var stateRoot = Path.Combine(_tempDir, "state");
        Directory.CreateDirectory(stateRoot);
        return HubOptions.LoadOrCreate(repoRootOverride: _tempDir, stateRootOverride: stateRoot);
    }

    [Test]
    public async Task ExecuteAsync_UnsupportedAction_Returns400WithExactShape()
    {
        var svc = new OrchFleetHoldService(CreateOptions());
        var res = await svc.ExecuteAsync("explode", CancellationToken.None);
        Assert.That(res.Ok, Is.False);
        Assert.That(res.StatusCode, Is.EqualTo(400));
        Assert.That(res.Body.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(res.Body.GetProperty("error").GetString(), Is.EqualTo("unsupported fleet hold action 'explode'"));
        Assert.That(res.Holds.GetArrayLength(), Is.EqualTo(0));
        Assert.That(res.Paused, Is.False);
        Assert.That(res.KeptText, Is.EqualTo(""));
    }

    [Test]
    public async Task PauseRepeatAndResume_VerifiesExactEventsStateStatusAndForeignHoldPreservation()
    {
        var opts = CreateOptions();
        var svc = new OrchFleetHoldService(opts);

        // 1. First pause on empty store sets exact 3 holds
        var p1 = await svc.ExecuteAsync("pause", CancellationToken.None);
        Assert.That(p1.Ok, Is.True);
        Assert.That(p1.StatusCode, Is.EqualTo(200));
        Assert.That(p1.Paused, Is.True);
        Assert.That(p1.KeptText, Is.EqualTo(""));
        Assert.That(p1.Body.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(p1.Body.GetProperty("action").GetString(), Is.EqualTo("pause"));
        Assert.That(p1.Body.GetProperty("actor").GetString(), Is.EqualTo("user-dashboard"));
        Assert.That(p1.Body.GetProperty("clickSeq").GetInt32(), Is.EqualTo(1));
        Assert.That(p1.Body.GetProperty("note").GetString(), Is.EqualTo("stops new runs; running ones finish"));
        var setNames = p1.Body.GetProperty("set").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.That(setNames, Is.EqualTo(new[] { "bridge-launch", "blender", "commits" }));
        Assert.That(p1.Body.GetProperty("already").GetArrayLength(), Is.EqualTo(0));
        Assert.That(p1.Holds[0].GetProperty("name").GetString(), Is.EqualTo("bridge-launch"));
        Assert.That(p1.Holds[0].GetProperty("reason").GetString(), Is.EqualTo("paused from dashboard"));
        Assert.That(p1.Holds[0].GetProperty("actor").GetString(), Is.EqualTo("user-dashboard"));
        Assert.That(p1.Holds[0].GetProperty("setSeq").GetInt32(), Is.EqualTo(2));
        Assert.That(p1.Holds[0].GetProperty("since").GetString(), Does.EndWith("Z"));

        // Verify empty bookings/decisions render "(empty)" and "(none)" in STATUS.md
        var md1 = File.ReadAllText(Path.Combine(opts.Config.StateRoot, "STATUS.md"));
        Assert.That(md1, Does.Contain("# orch status\r\nstore=ok\r\nholder=none\r\nqueue:\r\n  (empty)"));
        Assert.That(md1, Does.Contain("open decisions:\r\n  (none)"));
        Assert.That(md1, Does.Contain("cmd=user.click"));
        Assert.That(md1, Does.Contain("cmd=hold.set name=bridge-launch"));

        // Verify events.jsonl click words and hold.set fields
        var evLines1 = File.ReadAllLines(Path.Combine(opts.Config.StateRoot, "events.jsonl"));
        Assert.That(evLines1.Length, Is.EqualTo(4));
        using (var d0 = JsonDocument.Parse(evLines1[0]))
        {
            Assert.That(d0.RootElement.GetProperty("words").GetString(), Is.EqualTo("Pause all"));
            Assert.That(d0.RootElement.GetProperty("action").GetString(), Is.EqualTo("pause"));
        }

        // 2. Second pause reports all 3 in 'already'
        var p2 = await svc.ExecuteAsync("pause", CancellationToken.None);
        Assert.That(p2.Body.GetProperty("set").GetArrayLength(), Is.EqualTo(0));
        Assert.That(p2.Body.GetProperty("already").EnumerateArray().Select(e => e.GetString()).ToArray(),
            Is.EqualTo(new[] { "bridge-launch", "blender", "commits" }));

        // 3. Append foreign hold without trailing LF and with trailing CR to hit SplitLineBounds & AppendEventsDurable!
        var eventsPath = Path.Combine(opts.Config.StateRoot, "events.jsonl");
        var existing = File.ReadAllLines(eventsPath);
        var foreignSeq = existing.Length + 1;
        var foreignLine = JsonSerializer.Serialize(new
        {
            seq = foreignSeq, utc = "2026-11-29T00:00:00Z", actor = "codex",
            cmd = "hold.set", name = "custom-lock", reason = "manual qa"
        });
        File.WriteAllText(eventsPath, string.Join("\r\n", existing) + "\r\n" + foreignLine + "\r", new UTF8Encoding(false));

        // 4. Resume clears only dashboard holds, keeps foreign hold, emits hold.clear with userSeq == clickSeq
        var r1 = await svc.ExecuteAsync("resume", CancellationToken.None);
        Assert.That(r1.Ok, Is.True);
        Assert.That(r1.Paused, Is.True);
        Assert.That(r1.Body.GetProperty("action").GetString(), Is.EqualTo("resume"));
        Assert.That(r1.Body.GetProperty("actor").GetString(), Is.EqualTo("user-dashboard"));
        var clickSeq = r1.Body.GetProperty("clickSeq").GetInt32();
        Assert.That(r1.Body.GetProperty("cleared").EnumerateArray().Select(e => e.GetString()).ToArray(),
            Is.EqualTo(new[] { "bridge-launch", "blender", "commits" }));
        Assert.That(r1.Body.GetProperty("kept")[0].GetProperty("name").GetString(), Is.EqualTo("custom-lock"));
        Assert.That(r1.Body.GetProperty("kept")[0].GetProperty("actor").GetString(), Is.EqualTo("codex"));
        Assert.That(r1.Body.GetProperty("kept")[0].GetProperty("reason").GetString(), Is.EqualTo("manual qa"));
        Assert.That(r1.KeptText, Is.EqualTo("custom-lock (set by codex)"));

        var evLines2 = File.ReadAllLines(eventsPath);
        using (var dClick = JsonDocument.Parse(evLines2[foreignSeq]))
        {
            Assert.That(dClick.RootElement.GetProperty("words").GetString(), Is.EqualTo("Resume"));
            Assert.That(dClick.RootElement.GetProperty("action").GetString(), Is.EqualTo("resume"));
        }
        using (var dClr = JsonDocument.Parse(evLines2[foreignSeq + 1]))
        {
            Assert.That(dClr.RootElement.GetProperty("cmd").GetString(), Is.EqualTo("hold.clear"));
            Assert.That(dClr.RootElement.GetProperty("userSeq").GetInt32(), Is.EqualTo(clickSeq));
        }

        var md2 = File.ReadAllText(Path.Combine(opts.Config.StateRoot, "STATUS.md"));
        Assert.That(md2, Does.Contain("cmd=hold.clear name=commits"));
        Assert.That(md2, Does.Contain("name=custom-lock reason=manual qa actor=codex"));
    }

    [Test]
    public async Task StoreFolding_BookingsSortingDeadLimitDecisionsTailCapAndStaleLockTakeover()
    {
        var opts = CreateOptions();
        var root = opts.Config.StateRoot;
        var lines = new[]
        {
            @"{""seq"":1,""utc"":""2026-11-29T00:00:01Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""b0"",""owner"":""w0"",""kind"":""unity"",""booking"":""queued-first"",""note"":123}",
            @"{""seq"":2,""utc"":""2026-11-29T00:00:02Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""b1"",""owner"":""w1"",""kind"":""unity"",""booking"":""job1"",""note"":""n1""}",
            @"{""seq"":3,""utc"":""2026-11-29T00:00:03Z"",""actor"":""a"",""cmd"":""queue.go"",""id"":""b1""}",
            @"{""seq"":4,""utc"":""2026-11-29T00:00:04Z"",""actor"":""a"",""cmd"":""queue.amend"",""id"":""b1"",""booking"":""job1b"",""note"":""updated""}",
            @"{""seq"":5,""utc"":""2026-11-29T00:00:05Z"",""actor"":""a"",""cmd"":""queue.amend"",""id"":""b0"",""note"":null}",
            @"{""seq"":6,""utc"":""2026-11-29T00:00:06Z"",""actor"":""a"",""cmd"":""queue.amend"",""id"":""missing"",""booking"":""noop""}",
            @"{""seq"":7,""utc"":""2026-11-29T00:00:07Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""b2"",""owner"":""w2"",""kind"":""blender"",""booking"":""job2""}",
            @"{""seq"":8,""utc"":""2026-11-29T00:00:08Z"",""actor"":""a"",""cmd"":""queue.release"",""id"":""b2"",""result"":""pass""}",
            @"{""seq"":9,""utc"":""2026-11-29T00:00:09Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""b3"",""owner"":""w3"",""kind"":""unity"",""booking"":""job3""}",
            @"{""seq"":10,""utc"":""2026-11-29T00:00:10Z"",""actor"":""a"",""cmd"":""queue.cancel"",""id"":""b3""}",
            @"{""seq"":11,""utc"":""2026-11-29T00:00:11Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""b4"",""owner"":""w4"",""kind"":""unity"",""booking"":""job4""}",
            @"{""seq"":12,""utc"":""2026-11-29T00:00:12Z"",""actor"":""a"",""cmd"":""queue.release"",""id"":""b4"",""result"":""fail""}",
            @"{""seq"":13,""utc"":""2026-11-29T00:00:13Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""b5"",""owner"":""w5"",""kind"":""unity"",""booking"":""job5""}",
            @"{""seq"":14,""utc"":""2026-11-29T00:00:14Z"",""actor"":""a"",""cmd"":""queue.cancel"",""id"":""b5""}",
            @"{""seq"":15,""utc"":""2026-11-29T00:00:15Z"",""actor"":""a"",""cmd"":""hold.set"",""name"":""temp"",""reason"":""r""}",
            @"{""seq"":16,""utc"":""2026-11-29T00:00:16Z"",""actor"":""a"",""cmd"":""hold.clear"",""name"":""TEMP""}",
            @"{""seq"":17,""utc"":""2026-11-29T00:00:17Z"",""actor"":""a"",""cmd"":""decide.add"",""id"":""d1"",""question"":""q1?""}",
            @"{""seq"":18,""utc"":""2026-11-29T00:00:18Z"",""actor"":""a"",""cmd"":""decide.answer"",""id"":""d1"",""userSeq"":""17""}",
            @"{""seq"":19,""utc"":""2026-11-29T00:00:19Z"",""actor"":""a"",""cmd"":""decide.add"",""id"":""d2"",""question"":""q2?""}",
            @"{""seq"":20,""utc"":""2026-11-29T00:00:20Z"",""actor"":""a"",""cmd"":""decide.withdraw"",""id"":""d2"",""reason"":""obsolete""}",
            @"{""seq"":21,""utc"":""2026-11-29T00:00:21Z"",""actor"":""a"",""cmd"":""decide.add"",""id"":""d3"",""question"":""q3?""}"
        };
        File.WriteAllText(Path.Combine(root, "events.jsonl"), string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, ".lock"), @"{""pid"":999999,""utc"":""2020-01-01T00:00:00Z""}");

        var svc = new OrchFleetHoldService(opts);
        var res = await svc.ExecuteAsync("resume", CancellationToken.None);
        Assert.That(res.Ok, Is.True);
        Assert.That(res.Paused, Is.False);

        using var stateDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "state.json")));
        var rootEl = stateDoc.RootElement;
        Assert.That(rootEl.GetProperty("lastSeq").GetInt32(), Is.EqualTo(23));
        Assert.That(rootEl.GetProperty("holder").GetString(), Is.EqualTo("w1"));
        Assert.That(rootEl.GetProperty("holderBooking").GetString(), Is.EqualTo("b1"));
        var bks = rootEl.GetProperty("bookings");
        Assert.That(bks[0].GetProperty("note").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(bks[1].GetProperty("booking").GetString(), Is.EqualTo("job1b"));
        Assert.That(bks[1].GetProperty("note").GetString(), Is.EqualTo("updated"));
        Assert.That(bks[2].GetProperty("result").GetString(), Is.EqualTo("pass"));
        Assert.That(bks[2].GetProperty("releaseSeq").GetInt32(), Is.EqualTo(8));
        Assert.That(bks[3].GetProperty("cancelSeq").GetInt32(), Is.EqualTo(10));

        var decs = rootEl.GetProperty("decisions");
        Assert.That(decs[0].TryGetProperty("withdrawReason", out _), Is.False);
        Assert.That(decs[0].GetProperty("answerUserSeq").GetInt32(), Is.EqualTo(17));
        Assert.That(decs[1].GetProperty("withdrawReason").GetString(), Is.EqualTo("obsolete"));
        Assert.That(decs[2].GetProperty("state").GetString(), Is.EqualTo("open"));

        var statusMd = File.ReadAllText(Path.Combine(root, "STATUS.md"));
        // Active queue puts holding (b1) FIRST, then booked (b0) with holder=none
        var idxB1 = statusMd.IndexOf("1 id=b1 state=holding owner=w1 holder=w1 kind=unity booking=job1b", StringComparison.Ordinal);
        var idxB0 = statusMd.IndexOf("2 id=b0 state=booked owner=w0 holder=none kind=unity booking=queued-first", StringComparison.Ordinal);
        Assert.That(idxB1, Is.GreaterThan(0));
        Assert.That(idxB0, Is.GreaterThan(idxB1));
        // Dead bookings capped to newest 3 of 4, ordered descending (b5, b4, b3; b2 excluded!)
        Assert.That(statusMd, Does.Contain("released/cancelled: 4 total; newest 3:"));
        Assert.That(statusMd, Does.Contain("3 id=b5 state=cancelled"));
        Assert.That(statusMd, Does.Contain("4 id=b4 state=released-fail"));
        Assert.That(statusMd, Does.Contain("5 id=b3 state=cancelled"));
        Assert.That(statusMd, Does.Not.Contain("id=b2 state=released-pass"));
        // Tail events capped at 10 (seq=1..13 dropped, seq=14..23 kept, with id=, name=, deadPid=)
        Assert.That(statusMd, Does.Not.Contain("seq=13 "));
        Assert.That(statusMd, Does.Contain("seq=14 "));
        Assert.That(statusMd, Does.Contain(" id=b5"));
        Assert.That(statusMd, Does.Contain(" name=TEMP"));
        Assert.That(statusMd, Does.Contain("deadPid=999999"));
        Assert.That(statusMd, Does.Contain("id=d3 question=q3?"));
    }

    [TestCase("not-json", "tail-corrupt")]
    [TestCase("[]", "tail-corrupt")]
    [TestCase(@"{""seq"":2,""utc"":""2026-11-29T00:00:01Z"",""actor"":""a"",""cmd"":""user.click""}", "tail-corrupt")]
    [TestCase(@"{""seq"":1,""utc"":""not-a-date"",""actor"":""a"",""cmd"":""user.click""}", "tail-corrupt")]
    [TestCase(@"{""seq"":1,""utc"":""2026-11-29T00:00:01Z"",""actor"":"""",""cmd"":""user.click""}", "tail-corrupt")]
    [TestCase(@"{""seq"":1,""utc"":""2026-11-29T00:00:01Z"",""actor"":""a"",""cmd"":""""}", "tail-corrupt")]
    public async Task CorruptTailStore_RefusesWritesWith500(string badLine, string expectedHealth)
    {
        var opts = CreateOptions();
        File.WriteAllText(Path.Combine(opts.Config.StateRoot, "events.jsonl"), badLine + "\n", new UTF8Encoding(false));

        var svc = new OrchFleetHoldService(opts);
        var res = await svc.ExecuteAsync("pause", CancellationToken.None);
        Assert.That(res.Ok, Is.False);
        Assert.That(res.StatusCode, Is.EqualTo(500));
        Assert.That(res.Body.GetProperty("error").GetString(), Is.EqualTo($"store={expectedHealth}: writes refused"));
    }

    [Test]
    public async Task CorruptMidFile_BomNulInvalidUtf8AndTailResultField_Checked()
    {
        var opts = CreateOptions();
        var path = Path.Combine(opts.Config.StateRoot, "events.jsonl");
        File.WriteAllText(path, "bad-line-1\n{\"seq\":2,\"utc\":\"2026-11-29T00:00:01Z\",\"actor\":\"a\",\"cmd\":\"user.click\"}\n", new UTF8Encoding(false));
        var svc = new OrchFleetHoldService(opts);
        var mid = await svc.ExecuteAsync("pause", CancellationToken.None);
        Assert.That(mid.StatusCode, Is.EqualTo(500));
        Assert.That(mid.Body.GetProperty("error").GetString(), Is.EqualTo("store=corrupt: writes refused"));

        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{\"seq\":1,\"utc\":\"2026-11-29T00:00:01Z\",\"actor\":\"a\",\"cmd\":\"user.click\"}\n")]);
        Assert.That((await svc.ExecuteAsync("pause", CancellationToken.None)).StatusCode, Is.EqualTo(500));

        File.WriteAllBytes(path, [0xFF, 0xFE, 0x0A]);
        Assert.That((await svc.ExecuteAsync("pause", CancellationToken.None)).StatusCode, Is.EqualTo(500));

        File.WriteAllText(path, "{\"seq\":1}\0\n", new UTF8Encoding(false));
        Assert.That((await svc.ExecuteAsync("pause", CancellationToken.None)).StatusCode, Is.EqualTo(500));

        // Short events log with queue.release puts result=pass in tail STATUS.md
        File.WriteAllText(path,
            "{\"seq\":1,\"utc\":\"2026-11-29T00:00:01Z\",\"actor\":\"a\",\"cmd\":\"queue.book\",\"id\":\"r1\",\"owner\":\"w\",\"kind\":\"u\",\"booking\":\"j\"}\n" +
            "{\"seq\":2,\"utc\":\"2026-11-29T00:00:02Z\",\"actor\":\"a\",\"cmd\":\"queue.release\",\"id\":\"r1\",\"result\":\"pass\"}\n",
            new UTF8Encoding(false));
        var okRes = await svc.ExecuteAsync("resume", CancellationToken.None);
        Assert.That(okRes.Ok, Is.True);
        Assert.That(File.ReadAllText(Path.Combine(opts.Config.StateRoot, "STATUS.md")), Does.Contain(" id=r1 result=pass"));
    }

    [Test]
    public async Task ExecuteAsync_WhenServeActionMutexHeld_Returns409Busy()
    {
        var opts = CreateOptions();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(opts.Config.StateRoot.ToLowerInvariant())))[..24];
        using var heldEvent = new ManualResetEventSlim(false);
        using var releaseEvent = new ManualResetEventSlim(false);

        var holderTask = Task.Run(() =>
        {
            using var mtx = new Mutex(false, "Local\\OrchServeAction-" + hash);
            mtx.WaitOne();
            try
            {
                heldEvent.Set();
                releaseEvent.Wait(5000);
            }
            finally { mtx.ReleaseMutex(); }
        });

        heldEvent.Wait(2000);
        try
        {
            var svc = new OrchFleetHoldService(opts);
            var res = await svc.ExecuteAsync("pause", CancellationToken.None);
            Assert.That(res.Ok, Is.False);
            Assert.That(res.StatusCode, Is.EqualTo(409));
            Assert.That(res.Paused, Is.False);
            Assert.That(res.KeptText, Is.EqualTo(""));
            Assert.That(res.Holds.GetArrayLength(), Is.EqualTo(0));
            Assert.That(res.Body.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(res.Body.GetProperty("retry").GetBoolean(), Is.True);
            Assert.That(res.Body.GetProperty("error").GetString(), Is.EqualTo("action busy: refresh collector is running"));
        }
        finally
        {
            releaseEvent.Set();
            await holderTask;
        }
    }
}
