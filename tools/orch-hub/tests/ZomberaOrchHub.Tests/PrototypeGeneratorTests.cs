using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class PrototypeGeneratorTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly PrototypeGeneratorService _svc;

    public PrototypeGeneratorTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-proto-" + Guid.NewGuid().ToString("N")[..10]);
        var repo = Path.Combine(_tempRoot, "repo");
        var state = Path.Combine(_tempRoot, "state");
        Directory.CreateDirectory(repo);
        Directory.CreateDirectory(state);

        // Fake codex seam: writes index.html into current working dir (out/) and prints summary
        var fakeCodex = Path.Combine(_tempRoot, "fake-codex.cmd");
        File.WriteAllText(fakeCodex, """
            @echo off
            echo ^<!doctype html^>^<h1^>Codex Prototype OK^</h1^> > index.html
            echo Built interactive HUD prototype in index.html
            """);

        var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: state);
        var media = new OrchMediaService(opts);
        _svc = new PrototypeGeneratorService(opts, media, codexExeOverride: fakeCodex);
    }

    [Fact]
    public async Task PrototypeLifecycle_ValidatesRunsPreviewAndBlocksEscape()
    {
        var bc = new HubEventBroadcaster();
        Assert.Equal(400, _svc.StartAsync(new CreatePrototypeRequest("", "", "html-ui", "world", "high", null, null, null, null), "Cody", bc).Code);
        Assert.Equal(400, _svc.StartAsync(new CreatePrototypeRequest("Bad", "Build UI", "html-ui", "world", "high", Convert.ToBase64String("not a png"u8.ToArray()), "x.png", "image/png", null), "Cody", bc).Code);

        // Valid 1x1 PNG bytes
        byte[] validPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];
        var (code, body) = _svc.StartAsync(
            new CreatePrototypeRequest("Inventory HUD", "Rebuild inventory grid from screenshot", "html-ui", "gameplay", "high",
                Convert.ToBase64String(validPng), "hud.png", "image/png", null),
            "Cody", bc);
        Assert.Equal(202, code);

        using var startDoc = JsonDocument.Parse(JsonSerializer.Serialize(body));
        var id = startDoc.RootElement.GetProperty("item").GetProperty("id").GetString()!;

        string status = "running";
        for (int i = 0; i < 40; i++)
        {
            var (_, cur) = _svc.Get(id);
            using var d = JsonDocument.Parse(JsonSerializer.Serialize(cur));
            status = d.RootElement.GetProperty("item").GetProperty("status").GetString()!;
            if (status != "running") break;
            await Task.Delay(50);
        }

        Assert.Equal("completed", status);
        var (_, doneBody) = _svc.Get(id);
        using var doneDoc = JsonDocument.Parse(JsonSerializer.Serialize(doneBody));
        var item = doneDoc.RootElement.GetProperty("item");
        Assert.True(item.GetProperty("hasPreviewHtml").GetBoolean());
        Assert.Contains("Built interactive HUD prototype", item.GetProperty("codexResult").GetString());

        Assert.True(_svc.ResolveInputImage(id).Ok);
        Assert.True(_svc.ResolveOutputFile(id, "index.html").Ok);
        Assert.Equal(400, _svc.ResolveOutputFile(id, "../meta.json").StatusCode);
        Assert.Equal(200, _svc.Delete(id).Code);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
