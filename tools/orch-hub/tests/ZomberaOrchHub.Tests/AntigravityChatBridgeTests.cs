using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Hub;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class AntigravityChatBridgeTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly AntigravityChatBridgeService _svc;

    public AntigravityChatBridgeTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-agy-chat-" + Guid.NewGuid().ToString("N")[..10]);
        var repo = Path.Combine(_tempRoot, "repo");
        var state = Path.Combine(_tempRoot, "state");
        var brain = Path.Combine(_tempRoot, "brain");
        var logsDir = Path.Combine(brain, AntigravityChatBridgeService.DefaultConversationId, ".system_generated", "logs");
        Directory.CreateDirectory(repo);
        Directory.CreateDirectory(state);
        Directory.CreateDirectory(logsDir);

        File.WriteAllLines(Path.Combine(logsDir, "transcript.jsonl"), [
            """{"step_index":0,"source":"USER_EXPLICIT","type":"USER_INPUT","created_at":"2026-11-26T06:00:00Z","content":"<USER_REQUEST>\nAdd Orchestrator Dev group\n</USER_REQUEST>\n<ADDITIONAL_METADATA>ignored</ADDITIONAL_METADATA>"}""",
            """{"step_index":1,"source":"MODEL","type":"PLANNER_RESPONSE","created_at":"2026-11-26T06:00:05Z","model":"gemini-4-neon-xhigh","content":"Wired Orchestrator Dev directly to this Antigravity chat."}"""
        ]);

        var fakeAgy = Path.Combine(_tempRoot, "fake-agy.cmd");
        File.WriteAllText(fakeAgy, "@echo off\r\necho Fake Antigravity Reply OK\r\n");

        var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: state);
        _svc = new AntigravityChatBridgeService(opts, brainRootOverride: brain, agyExeOverride: fakeAgy);
    }

    [Fact]
    public async Task StateConfigAndDispatch_WorkCleanlyWithTranscriptAndFakeAgy()
    {
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(_svc.GetState(20))))
        {
            var r = doc.RootElement;
            Assert.Equal(AntigravityChatBridgeService.DefaultConversationId, r.GetProperty("conversationId").GetString());
            Assert.True(r.GetProperty("agyAvailable").GetBoolean());
            var msgs = r.GetProperty("messages");
            Assert.Equal(2, msgs.GetArrayLength());
            Assert.Equal("Add Orchestrator Dev group", msgs[0].GetProperty("text").GetString());
            Assert.Contains("Wired Orchestrator Dev", msgs[1].GetProperty("text").GetString());
        }

        Assert.Equal(400, _svc.UpdateConfig(new OrchDevConfigRequest("../bad", null, null)).Code);
        Assert.Equal(400, _svc.UpdateConfig(new OrchDevConfigRequest(null, null, "invalid-mode")).Code);
        Assert.Equal(200, _svc.UpdateConfig(new OrchDevConfigRequest(null, "Orchestrator Dev", "auto")).Code);

        var broadcaster = new HubEventBroadcaster();
        Assert.Equal(400, _svc.SendAsync("   ", "Cody", broadcaster).Code);
        var (code, _) = _svc.SendAsync("Check status of Hub build", "Cody", broadcaster);
        Assert.Equal(202, code);

        // Wait briefly for fake-agy.cmd background task to complete
        for (int i = 0; i < 30; i++)
        {
            using var d = JsonDocument.Parse(JsonSerializer.Serialize(_svc.GetState(20)));
            if (!d.RootElement.GetProperty("busy").GetBoolean()) break;
            await Task.Delay(50);
        }

        using var after = JsonDocument.Parse(JsonSerializer.Serialize(_svc.GetState(20)));
        Assert.False(after.RootElement.GetProperty("busy").GetBoolean());
        var allTexts = after.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("text").GetString()).ToList();
        Assert.Contains(allTexts, t => t is not null && t.Contains("Fake Antigravity Reply OK"));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
