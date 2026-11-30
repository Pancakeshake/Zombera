using System.Text;
using System.Text.Json;
using NUnit.Framework;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace OrchMutation.OrchCore.Tests;

[TestFixture]
public sealed class OrchMediaSecurityTests
{
    private string _tempDir = "";

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "orch-mut-media-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private (OrchMediaService Svc, HubOptions Opts) CreateService()
    {
        var stateRoot = Path.Combine(_tempDir, "state");
        Directory.CreateDirectory(stateRoot);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: _tempDir, stateRootOverride: stateRoot);
        return (new OrchMediaService(opts), opts);
    }

    private static byte[] MakePng() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3, 4];
    private static byte[] MakeJpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46, 0, 1];
    private static byte[] MakeGif89() => Encoding.ASCII.GetBytes("GIF89a123456");
    private static byte[] MakeGif87() => Encoding.ASCII.GetBytes("GIF87a123456");
    private static byte[] MakeWebp() => Encoding.ASCII.GetBytes("RIFF1234WEBP1234");

    [Test]
    public void DetectMagic_ChecksEveryMagicByteAndLengthBoundary()
    {
        Assert.That(OrchMediaService.DetectMagic(MakePng()), Is.EqualTo(("image/png", "png")));
        for (var i = 0; i < 8; i++)
        {
            var bad = MakePng();
            bad[i] ^= 0xFF;
            Assert.That(OrchMediaService.DetectMagic(bad), Is.Null, $"Corrupted PNG byte {i} must return null");
        }

        Assert.That(OrchMediaService.DetectMagic(MakeJpeg()), Is.EqualTo(("image/jpeg", "jpg")));
        for (var i = 0; i < 3; i++)
        {
            var bad = MakeJpeg();
            bad[i] ^= 0xFF;
            Assert.That(OrchMediaService.DetectMagic(bad), Is.Null, $"Corrupted JPEG byte {i} must return null");
        }

        Assert.That(OrchMediaService.DetectMagic(MakeGif89()), Is.EqualTo(("image/gif", "gif")));
        Assert.That(OrchMediaService.DetectMagic(MakeGif87()), Is.EqualTo(("image/gif", "gif")));
        Assert.That(OrchMediaService.DetectMagic(Encoding.ASCII.GetBytes("GIF99a123456")), Is.Null);

        Assert.That(OrchMediaService.DetectMagic(MakeWebp()), Is.EqualTo(("image/webp", "webp")));
        Assert.That(OrchMediaService.DetectMagic(Encoding.ASCII.GetBytes("RIFF1234AVI 1234")), Is.Null);
        Assert.That(OrchMediaService.DetectMagic(Encoding.ASCII.GetBytes("XXXX1234WEBP1234")), Is.Null);
        Assert.That(OrchMediaService.DetectMagic(Encoding.ASCII.GetBytes("RIFF1234WEBP123")), Is.Null); // 15 bytes < 16
        Assert.That(OrchMediaService.DetectMagic(new byte[11]), Is.Null);
    }

    [Test]
    public void SaveAndReadChatMedia_ValidatesExactErrorsMetaJsonBoundsAndSanitization()
    {
        var (svc, opts) = CreateService();

        var badMime = svc.SaveUploadedImage("a.txt", "text/plain", "AAAA", "u");
        Assert.That(badMime.StatusCode, Is.EqualTo(400));
        Assert.That(badMime.Error, Is.EqualTo("upload MIME must be PNG, JPEG, WebP or GIF"));

        var emptyB64 = svc.SaveUploadedImage("a.png", "image/png", "  ", "u");
        Assert.That(emptyB64.StatusCode, Is.EqualTo(400));
        Assert.That(emptyB64.Error, Is.EqualTo("upload image payload missing or too large"));

        var badB64 = svc.SaveUploadedImage("a.png", "image/png", "not!base64@@@", "u");
        Assert.That(badB64.StatusCode, Is.EqualTo(400));
        Assert.That(badB64.Error, Is.EqualTo("upload data is not valid base64"));

        var mismatch = svc.SaveUploadedImage("a.png", "image/png", Convert.ToBase64String(MakeJpeg()), "u");
        Assert.That(mismatch.StatusCode, Is.EqualTo(400));
        Assert.That(mismatch.Error, Is.EqualTo("upload bytes do not match declared image MIME type"));

        var tooBig = svc.SaveUploadedImage("a.png", "image/png", Convert.ToBase64String(new byte[4 * 1024 * 1024 + 1]), "u");
        Assert.That(tooBig.StatusCode, Is.EqualTo(413));
        Assert.That(tooBig.Error, Is.EqualTo("upload image exceeds 4 MiB limit"));

        // Valid upload + exact meta JSON check + idempotent re-upload
        var png = MakePng();
        var up = svc.SaveUploadedImage(@"..\..\evil<>*.png", " IMAGE/PNG ", Convert.ToBase64String(png), "Cody");
        Assert.That(up.Ok, Is.True);
        Assert.That(up.StatusCode, Is.EqualTo(200));
        Assert.That(up.Mime, Is.EqualTo("image/png"));
        Assert.That(up.Ext, Is.EqualTo("png"));
        Assert.That(up.Bytes, Is.EqualTo(png.Length));
        Assert.That(up.Alt, Is.EqualTo("evil___.png"));
        var metaPath = Path.Combine(opts.Config.StateRoot, "media", "chat", "meta", up.Id + ".json");
        using (var doc = JsonDocument.Parse(File.ReadAllText(metaPath)))
        {
            Assert.That(doc.RootElement.GetProperty("caption").GetString(), Is.EqualTo("Uploaded via Hub by Cody"));
            Assert.That(doc.RootElement.GetProperty("source").GetString(), Is.EqualTo("user-upload"));
            Assert.That(doc.RootElement.GetProperty("sourceKind").GetString(), Is.EqualTo("upload"));
        }

        // Sanitization edge cases: null, "...", exactly 120 chars, > 120 chars
        Assert.That(svc.SaveUploadedImage(null, "image/webp", Convert.ToBase64String(MakeWebp()), "u").Alt, Is.EqualTo("image.png"));
        Assert.That(svc.SaveUploadedImage("...", "image/jpeg", Convert.ToBase64String(MakeJpeg()), "u").Alt, Is.EqualTo("image.png"));
        var name120 = new string('b', 116) + ".gif";
        Assert.That(svc.SaveUploadedImage(name120, "image/gif", Convert.ToBase64String(MakeGif89()), "u").Alt, Is.EqualTo(name120));
        var name140 = new string('a', 140) + ".gif";
        Assert.That(svc.SaveUploadedImage(name140, "image/gif", Convert.ToBase64String(MakeGif89()), "u").Alt!.Length, Is.EqualTo(120));

        // ReadChatMedia exact status & errors
        var read = svc.ReadChatMedia(up.Id!);
        Assert.That(read.Ok, Is.True);
        Assert.That(read.Mime, Is.EqualTo("image/png"));
        Assert.That(read.Bytes, Is.EqualTo(png));

        var inv = svc.ReadChatMedia("../etc/passwd");
        Assert.That(inv.StatusCode, Is.EqualTo(400));
        Assert.That(inv.Error, Is.EqualTo("media: invalid id"));

        var miss = svc.ReadChatMedia(new string('a', 64));
        Assert.That(miss.StatusCode, Is.EqualTo(404));
        Assert.That(miss.Error, Is.EqualTo("media: not found"));

        var badId = new string('b', 64);
        var metaDir = Path.Combine(opts.Config.StateRoot, "media", "chat", "meta");
        File.WriteAllText(Path.Combine(metaDir, badId + ".json"), @"{""mime"":""image/png"",""ext"":""jpg""}");
        var badMeta = svc.ReadChatMedia(badId);
        Assert.That(badMeta.StatusCode, Is.EqualTo(404));
        Assert.That(badMeta.Error, Is.EqualTo("media: invalid metadata"));

        File.WriteAllText(Path.Combine(metaDir, badId + ".json"), "{broken");
        var errMeta = svc.ReadChatMedia(badId);
        Assert.That(errMeta.StatusCode, Is.EqualTo(500));
        Assert.That(errMeta.Error, Is.EqualTo("media: read error"));

        File.Delete(up.BlobPath!);
        var missBlob = svc.ReadChatMedia(up.Id!);
        Assert.That(missBlob.StatusCode, Is.EqualTo(404));
        Assert.That(missBlob.Error, Is.EqualTo("media: blob missing"));
    }

    [Test]
    public void ReadControlMediaAndBuildingLayout_ChecksExactErrorsAndExactSizeBounds()
    {
        var (svc, _) = CreateService();

        var badKind = svc.ReadControlMedia("other", "seed-1");
        Assert.That(badKind.StatusCode, Is.EqualTo(400));
        Assert.That(badKind.Error, Is.EqualTo("control-media: unsupported kind"));

        var badId = svc.ReadControlMedia("chain-map", "../seed-1");
        Assert.That(badId.StatusCode, Is.EqualTo(400));
        Assert.That(badId.Error, Is.EqualTo("control-media: invalid map id"));

        var notFound = svc.ReadControlMedia("chain-map", "seed-1");
        Assert.That(notFound.StatusCode, Is.EqualTo(404));
        Assert.That(notFound.Error, Is.EqualTo("control-media: map image not found"));

        var imgDir = Path.Combine(_tempDir, "artifacts", "offline-world", "chain", "img");
        Directory.CreateDirectory(imgDir);
        File.WriteAllBytes(Path.Combine(imgDir, "chain-seed-1.png"), Array.Empty<byte>());
        var emptyImg = svc.ReadControlMedia("chain-map", "seed-1");
        Assert.That(emptyImg.StatusCode, Is.EqualTo(413));
        Assert.That(emptyImg.Error, Is.EqualTo("control-media: map image exceeds 8 MiB bound"));

        var imgBytes = MakePng();
        File.WriteAllBytes(Path.Combine(imgDir, "chain-seed-2.png"), imgBytes);
        var okImg = svc.ReadControlMedia("chain-map", "seed-2");
        Assert.That(okImg.Ok, Is.True);
        Assert.That(okImg.Mime, Is.EqualTo("image/png"));
        Assert.That(okImg.Bytes, Is.EqualTo(imgBytes));

        // Building layout exact errors & exact 262_144 boundary
        var badL = svc.ReadControlBuildingLayout("../secret");
        Assert.That(badL.StatusCode, Is.EqualTo(400));
        Assert.That(JsonSerializer.Serialize(badL.Body), Does.Contain("control-layout: invalid building id"));

        var missL = svc.ReadControlBuildingLayout("missing-house");
        Assert.That(missL.StatusCode, Is.EqualTo(404));
        Assert.That(JsonSerializer.Serialize(missL.Body), Does.Contain("control-layout: building layout not found"));

        var layoutDir = Path.Combine(_tempDir, "artifacts", "offline-world", "building-library", "layouts");
        Directory.CreateDirectory(layoutDir);
        // Exactly 262_144 bytes -> 200 OK; 262_145 bytes -> 413!
        var exactJson = "{\"rooms\":1}" + new string(' ', 262_144 - 11);
        File.WriteAllText(Path.Combine(layoutDir, "exact-house.json"), exactJson);
        Assert.That(svc.ReadControlBuildingLayout("exact-house").StatusCode, Is.EqualTo(200));

        File.WriteAllText(Path.Combine(layoutDir, "big-house.json"), exactJson + " ");
        var bigL = svc.ReadControlBuildingLayout("big-house");
        Assert.That(bigL.StatusCode, Is.EqualTo(413));
        Assert.That(JsonSerializer.Serialize(bigL.Body), Does.Contain("control-layout: file too large"));

        File.WriteAllText(Path.Combine(layoutDir, "bad-house.json"), "{bad");
        var errL = svc.ReadControlBuildingLayout("bad-house");
        Assert.That(errL.StatusCode, Is.EqualTo(500));
        Assert.That(JsonSerializer.Serialize(errL.Body), Does.Contain("control-layout: invalid layout JSON"));

        File.WriteAllText(Path.Combine(layoutDir, "ranch-1.json"), @"{""rooms"":3}");
        var okL = svc.ReadControlBuildingLayout("ranch-1");
        Assert.That(okL.StatusCode, Is.EqualTo(200));
        Assert.That(JsonSerializer.Serialize(okL.Body), Does.Contain("\"rooms\":3"));
    }
}
