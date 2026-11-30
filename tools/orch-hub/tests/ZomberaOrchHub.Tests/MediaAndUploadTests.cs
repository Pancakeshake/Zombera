using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace ZomberaOrchHub.Tests;

public sealed class MediaAndUploadTests
{
    // Valid 1x1 transparent PNG
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    [Fact]
    public async Task UploadValidPng_StoresCompatibleBlobAndServesImmutableMedia()
    {
        await using var hub = await TestHubHost.CreateAsync();
        var (cookie, csrf) = await hub.LoginLanUserAsync("192.168.1.50", "Cody");

        using var upReq = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/api/chat-media")
        {
            Content = JsonContent.Create(new { name = "annotated-lot024.png", mime = "image/png", data = Convert.ToBase64String(TinyPng) })
        };
        upReq.Headers.Add("X-Test-Remote-Ip", "192.168.1.50");
        upReq.Headers.Add("Cookie", cookie);
        upReq.Headers.Add("X-Orch-Token", csrf);

        var upRes = await hub.Client.SendAsync(upReq);
        Assert.Equal(HttpStatusCode.OK, upRes.StatusCode);

        using var doc = JsonDocument.Parse(await upRes.Content.ReadAsStringAsync());
        var mediaId = doc.RootElement.GetProperty("media").GetProperty("id").GetString()!;
        Assert.Matches("^[a-f0-9]{64}$", mediaId);

        // Verify disk compatibility with OrchChatMedia.ps1
        var blobPath = Path.Combine(hub.StateRoot, "media", "chat", "blobs", mediaId + ".png");
        var metaPath = Path.Combine(hub.StateRoot, "media", "chat", "meta", mediaId + ".json");
        Assert.True(File.Exists(blobPath));
        Assert.True(File.Exists(metaPath));

        // Fetch back via GET /media/{id}
        using var getReq = new HttpRequestMessage(HttpMethod.Get, $"http://192.168.1.10:8790/media/{mediaId}");
        getReq.Headers.Add("X-Test-Remote-Ip", "192.168.1.50");
        getReq.Headers.Add("Cookie", cookie);
        var getRes = await hub.Client.SendAsync(getReq);
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        Assert.Equal("image/png", getRes.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TinyPng, await getRes.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task UploadSpoofedMime_AndPathTraversal_AreRejected()
    {
        await using var hub = await TestHubHost.CreateAsync();
        var (cookie, csrf) = await hub.LoginLanUserAsync("192.168.1.50", "Cody");

        // Text bytes claiming image/png -> 400
        using var badReq = new HttpRequestMessage(HttpMethod.Post, "http://192.168.1.10:8790/api/chat-media")
        {
            Content = JsonContent.Create(new { name = "evil.png", mime = "image/png", data = Convert.ToBase64String(Encoding.UTF8.GetBytes("<script>alert(1)</script>")) })
        };
        badReq.Headers.Add("X-Test-Remote-Ip", "192.168.1.50");
        badReq.Headers.Add("Cookie", cookie);
        badReq.Headers.Add("X-Orch-Token", csrf);
        Assert.Equal(HttpStatusCode.BadRequest, (await hub.Client.SendAsync(badReq)).StatusCode);

        // Traversal on control-media & control-layout -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await hub.Client.GetAsync("http://127.0.0.1:8790/api/control-media?kind=chain-map&id=../../secret")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hub.Client.GetAsync("http://127.0.0.1:8790/api/control-layout?id=../secrets")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hub.Client.GetAsync("http://127.0.0.1:8790/media/not-a-sha256")).StatusCode);
    }
}
