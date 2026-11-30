using System.Reflection;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace OrchMutation.OrchCore.Tests;

[TestFixture]
public sealed class OrchCoreRound3PrecisionTests
{
    private string _tempDir = "";

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "orch-mut-r3-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private (HubOptions Opts, OrchFleetHoldService Hold, OrchMediaService Media) CreateServices()
    {
        var stateRoot = Path.Combine(_tempDir, "state");
        Directory.CreateDirectory(stateRoot);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: _tempDir, stateRootOverride: stateRoot);
        return (opts, new OrchFleetHoldService(opts), new OrchMediaService(opts));
    }

    [Test]
    public async Task FleetHold_TwoForeignHoldsTakeoverSeqEmptyFileAndDeadBookingMaxOrder()
    {
        var (opts, hold, _) = CreateServices();
        var root = opts.Config.StateRoot;
        var evPath = Path.Combine(root, "events.jsonl");

        // 0-byte events.jsonl must NOT prepend an empty leading newline!
        File.WriteAllBytes(evPath, Array.Empty<byte>());
        var p0 = await hold.ExecuteAsync("pause", CancellationToken.None);
        Assert.That(p0.Ok, Is.True);
        Assert.That(File.ReadAllText(evPath).StartsWith('{'), Is.True);

        // Build store with: numeric owner/booking (ReadString non-string), non-string amend booking ignored,
        // two foreign holds (tests ", " join), dead booking ordering where BookSeq=1 Released=8 beats BookSeq=3 Released=5,
        // and stale lock takeover verifying exact cmd="store.lock-takeover" in both events.jsonl and STATUS.md!
        var lines = new[]
        {
            @"{""seq"":1,""utc"":""2026-11-29T00:00:01Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""early-late-rel"",""owner"":42,""kind"":""u"",""booking"":""j1""}",
            @"{""seq"":2,""utc"":""2026-11-29T00:00:02Z"",""actor"":""a"",""cmd"":""queue.amend"",""id"":""early-late-rel"",""booking"":999,""note"":""kept-note""}",
            @"{""seq"":3,""utc"":""2026-11-29T00:00:03Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""mid-early-rel"",""owner"":""w2"",""kind"":""u"",""booking"":""j2""}",
            @"{""seq"":4,""utc"":""2026-11-29T00:00:04Z"",""actor"":""a"",""cmd"":""queue.release"",""id"":""mid-early-rel"",""result"":""pass""}",
            @"{""seq"":5,""utc"":""2026-11-29T00:00:05Z"",""actor"":""a"",""cmd"":""queue.release"",""id"":""early-late-rel"",""result"":""fail""}",
            @"{""seq"":6,""utc"":""2026-11-29T00:00:06Z"",""actor"":""user-dashboard"",""cmd"":""hold.set"",""name"":""blender"",""reason"":""r""}",
            @"{""seq"":7,""utc"":""2026-11-29T00:00:07Z"",""actor"":""user-dashboard"",""cmd"":""hold.set"",""name"":""commits"",""reason"":""r""}",
            @"{""seq"":8,""utc"":""2026-11-29T00:00:08Z"",""actor"":""codex"",""cmd"":""hold.set"",""name"":""hold-a"",""reason"":""ra""}",
            @"{""seq"":9,""utc"":""2026-11-29T00:00:09Z"",""actor"":""claude"",""cmd"":""hold.set"",""name"":""hold-b"",""reason"":""rb""}",
            @"{""seq"":10,""utc"":""2026-11-29T00:00:10Z"",""actor"":""a"",""cmd"":""decide.add"",""id"":""d1"",""question"":""q?""}",
            @"{""seq"":11,""utc"":""2026-11-29T00:00:11Z"",""actor"":""cody"",""cmd"":""decide.answer"",""id"":""d1"",""userSeq"":10}"
        };
        File.WriteAllText(evPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(root, ".lock"), @"{""pid"":999998,""utc"":""2020-01-01T00:00:00Z""}");

        var res = await hold.ExecuteAsync("resume", CancellationToken.None);
        Assert.That(res.Ok, Is.True);
        Assert.That(res.Body.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(res.KeptText, Is.EqualTo("hold-a (set by codex), hold-b (set by claude)"));

        // Verify takeover line & strictly increasing hold.clear sequences
        var allEvs = File.ReadAllLines(evPath);
        Assert.That(allEvs.Length, Is.EqualTo(15)); // 11 + takeover + click + 2 hold.clear
        using (var dTake = JsonDocument.Parse(allEvs[11]))
        {
            Assert.That(dTake.RootElement.GetProperty("seq").GetInt32(), Is.EqualTo(12));
            Assert.That(dTake.RootElement.GetProperty("cmd").GetString(), Is.EqualTo("store.lock-takeover"));
            Assert.That(dTake.RootElement.GetProperty("deadPid").GetInt32(), Is.EqualTo(999998));
        }
        using (var dClr2 = JsonDocument.Parse(allEvs[14]))
        {
            Assert.That(dClr2.RootElement.GetProperty("seq").GetInt32(), Is.EqualTo(15));
        }

        // Verify state.json exact properties on bookings & decisions
        using (var st = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "state.json"))))
        {
            var b0 = st.RootElement.GetProperty("bookings")[0];
            Assert.That(b0.GetProperty("owner").GetString(), Is.EqualTo("42"));
            Assert.That(b0.GetProperty("booking").GetString(), Is.EqualTo("j1")); // non-string amend ignored!
            Assert.That(b0.GetProperty("note").GetString(), Is.EqualTo("kept-note"));
            var d0 = st.RootElement.GetProperty("decisions")[0];
            Assert.That(d0.GetProperty("id").GetString(), Is.EqualTo("d1"));
            Assert.That(d0.GetProperty("question").GetString(), Is.EqualTo("q?"));
            Assert.That(d0.GetProperty("state").GetString(), Is.EqualTo("answered"));
            Assert.That(d0.GetProperty("addSeq").GetInt32(), Is.EqualTo(10));
            Assert.That(d0.GetProperty("answerSeq").GetInt32(), Is.EqualTo(11));
            Assert.That(d0.GetProperty("answerUserSeq").GetInt32(), Is.EqualTo(10));
            Assert.That(d0.GetProperty("answeredBy").GetString(), Is.EqualTo("cody"));
            Assert.That(d0.GetProperty("answeredAt").GetString(), Is.EqualTo("2026-11-29T00:00:11Z"));
        }

        // Verify STATUS.md exact sections & dead booking ordering (early-late-rel released at 5 BEFORE mid-early-rel released at 4!)
        var md = File.ReadAllText(Path.Combine(root, "STATUS.md"));
        Assert.That(md, Does.Contain("holds:\r\n"));
        Assert.That(md, Does.Contain("dispatch inbox: 0 new\r\n"));
        Assert.That(md, Does.Contain("last events:\r\n"));
        Assert.That(md, Does.Contain("cmd=store.lock-takeover deadPid=999998"));
        var idxLate = md.IndexOf("id=early-late-rel state=released-fail", StringComparison.Ordinal);
        var idxEarly = md.IndexOf("id=mid-early-rel state=released-pass", StringComparison.Ordinal);
        Assert.That(idxLate, Is.GreaterThan(0));
        Assert.That(idxEarly, Is.GreaterThan(idxLate));
    }

    [Test]
    public void MediaSecurity_ChecksIsSafeChildPathPrefixTrapMetadataEdgeCasesAndErrorFlags()
    {
        var (opts, _, media) = CreateServices();
        var isSafe = typeof(OrchMediaService).GetMethod("IsSafeChildPath", BindingFlags.NonPublic | BindingFlags.Static)!;

        // IsSafeChildPath: valid child, traversal escape, sibling-prefix trap (e.g., C:\root2 vs C:\root\), invalid chars
        var root = Path.Combine(_tempDir, "safe");
        Directory.CreateDirectory(root);
        Assert.That((bool)isSafe.Invoke(null, new object[] { Path.Combine(root, "a.png"), root })!, Is.True);
        Assert.That((bool)isSafe.Invoke(null, new object[] { Path.Combine(root, "..", "escape.png"), root })!, Is.False);
        Assert.That((bool)isSafe.Invoke(null, new object[] { Path.Combine(_tempDir, "safe2", "a.png"), root })!, Is.False);
        Assert.That((bool)isSafe.Invoke(null, new object[] { "\0bad", root })!, Is.False);

        // SaveUploadedImage: meta file ends with \n, NO UTF-8 BOM, stagedUtc ISO format, sanitize "." and forward slash
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3, 4];
        var up = media.SaveUploadedImage("dir/sub/ok.png", "image/png", Convert.ToBase64String(png), "Cody");
        Assert.That(up.Alt, Is.EqualTo("ok.png"));
        var metaPath = Path.Combine(opts.Config.StateRoot, "media", "chat", "meta", up.Id + ".json");
        var metaBytes = File.ReadAllBytes(metaPath);
        Assert.That(metaBytes[0], Is.Not.EqualTo(0xEF)); // UTF8 without BOM
        Assert.That(metaBytes[^1], Is.EqualTo((byte)'\n'));
        using (var doc = JsonDocument.Parse(metaBytes))
        {
            Assert.That(doc.RootElement.GetProperty("stagedUtc").GetString(), Does.Match(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$"));
        }

        Assert.That(media.SaveUploadedImage(".", "image/png", Convert.ToBase64String(png), "Cody").Alt, Is.EqualTo("image.png"));
        Assert.That(media.SaveUploadedImage("..", "image/png", Convert.ToBase64String(png), "Cody").Alt, Is.EqualTo("image.png"));

        // ReadChatMedia with missing mime/ext keys
        var badId = new string('c', 64);
        var metaDir = Path.Combine(opts.Config.StateRoot, "media", "chat", "meta");
        File.WriteAllText(Path.Combine(metaDir, badId + ".json"), @"{""mime"":null,""ext"":null}");
        var rNull = media.ReadChatMedia(badId);
        Assert.That(rNull.Ok, Is.False);
        Assert.That(rNull.StatusCode, Is.EqualTo(404));

        // ReadControlMedia > 8 MiB rejected with Ok=false, 413; all error paths assert Ok=false
        var imgDir = Path.Combine(_tempDir, "artifacts", "offline-world", "chain", "img");
        Directory.CreateDirectory(imgDir);
        using (var fs = File.Create(Path.Combine(imgDir, "chain-seed-9.png"))) fs.SetLength(8L * 1024L * 1024L + 1L);
        var huge = media.ReadControlMedia("chain-map", "seed-9");
        Assert.That(huge.Ok, Is.False);
        Assert.That(huge.StatusCode, Is.EqualTo(413));
        Assert.That(media.ReadControlMedia("bad", "seed-1").Ok, Is.False);
        Assert.That(media.ReadControlMedia("chain-map", "bad").Ok, Is.False);
        Assert.That(media.ReadControlMedia("chain-map", "seed-88").Ok, Is.False);

        // Control layout error payloads explicitly assert ok: false
        Assert.That(JsonSerializer.Serialize(media.ReadControlBuildingLayout("..").Body), Does.Contain("\"ok\":false"));
        Assert.That(JsonSerializer.Serialize(media.ReadControlBuildingLayout("no-such").Body), Does.Contain("\"ok\":false"));

        // Wrong magic bytes -> Ok=false, 400
        var upBadMagic = media.SaveUploadedImage("bad.png", "image/png", Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }), "Cody");
        Assert.That(upBadMagic.Ok, Is.False);
        Assert.That(upBadMagic.StatusCode, Is.EqualTo(400));
    }

    private static readonly string Exact4MiBPngBase64 = BuildSizedPngBase64(4 * 1024 * 1024);
    private static readonly string Over4MiBPngBase64 = BuildSizedPngBase64(4 * 1024 * 1024 + 1);

    private static string BuildSizedPngBase64(int length)
    {
        var buf = new byte[length];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3, 4];
        Array.Copy(sig, buf, sig.Length);
        return Convert.ToBase64String(buf);
    }

    [Test]
    public void MediaSecurity_ExactUploadAndControlSizeBoundaries()
    {
        var (_, _, media) = CreateServices();
        var upExact = media.SaveUploadedImage("exact.png", "image/png", Exact4MiBPngBase64, "Cody");
        Assert.That(upExact.Ok, Is.True);
        var upOver = media.SaveUploadedImage("over.png", "image/png", Over4MiBPngBase64, "Cody");
        Assert.That(upOver.Ok, Is.False);
        Assert.That(upOver.StatusCode, Is.EqualTo(413));

        var imgDir = Path.Combine(_tempDir, "artifacts", "offline-world", "chain", "img");
        Directory.CreateDirectory(imgDir);
        using (var fs8 = File.Create(Path.Combine(imgDir, "chain-seed-8.png"))) fs8.SetLength(8L * 1024L * 1024L);
        var ok8 = media.ReadControlMedia("chain-map", "seed-8");
        Assert.That(ok8.Ok, Is.True);
        Assert.That(ok8.StatusCode, Is.EqualTo(200));
    }

    [Test]
    public async Task FleetHold_CrlfWithoutTrailingLfEmptyStatusSectionsNullHolderAndNullReadString()
    {
        var (opts, hold, _) = CreateServices();
        var root = opts.Config.StateRoot;
        var evPath = Path.Combine(root, "events.jsonl");

        // CRLF line ending WITHOUT trailing LF (exercises SplitLineBounds L101 and L108 len>0 && bytes[^1]==13),
        // plus explicit null owner (exercises ReadString ValueKind != JsonValueKind.Null) and empty STATUS.md sections!
        var line1 = @"{""seq"":1,""utc"":""2026-11-29T00:00:01Z"",""actor"":""a"",""cmd"":""queue.book"",""id"":""b1"",""owner"":null,""kind"":""u"",""booking"":""j1""}";
        var line2 = @"{""seq"":2,""utc"":""2026-11-29T00:00:02Z"",""actor"":""a"",""cmd"":""queue.cancel"",""id"":""b1""}";
        File.WriteAllBytes(evPath, Encoding.UTF8.GetBytes(line1 + "\r\n" + line2 + "\r"));

        var res = await hold.ExecuteAsync("resume", CancellationToken.None);
        Assert.That(res.Ok, Is.True);
        var md = File.ReadAllText(Path.Combine(root, "STATUS.md"));
        Assert.That(md, Does.Contain("holder=none\r\n"));
        Assert.That(md, Does.Contain("holds:\r\n  (none)\r\n"));
        Assert.That(md, Does.Contain("open decisions:\r\n  (none)\r\n"));
        Assert.That(md, Does.Contain("id=b1 state=cancelled owner= holder=none kind=u booking=j1"));

        // Direct reflection check on BuildStatusMarkdown with empty tail (kills L336 "(none)" NoCoverage)
        var buildMd = typeof(OrchFleetHoldService).GetMethod("BuildStatusMarkdown", BindingFlags.NonPublic | BindingFlags.Static)!;
        var emptyStore = Activator.CreateInstance(typeof(OrchFleetHoldService).GetNestedType("FoldedStore", BindingFlags.NonPublic)!)!;
        var tailType = typeof(OrchFleetHoldService).GetNestedType("EventTailSummary", BindingFlags.NonPublic)!;
        var emptyTail = Activator.CreateInstance(typeof(List<>).MakeGenericType(tailType))!;
        var emptyMd = (string)buildMd.Invoke(null, new[] { emptyStore, null, emptyTail })!;
        Assert.That(emptyMd, Does.Contain("last events:\r\n  (none)"));
        Assert.That(emptyMd, Does.Contain("holder=none\r\n"));
        Assert.That(emptyMd, Does.Contain("holds:\r\n  (none)\r\n"));
    }
}
