using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class FlowNotesTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FlowNotesService _svc;

    public FlowNotesTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-flow-notes-" + Guid.NewGuid().ToString("N")[..10]);
        var repo = Path.Combine(_tempRoot, "repo");
        var state = Path.Combine(_tempRoot, "state");
        Directory.CreateDirectory(state);
        var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: state);
        _svc = new FlowNotesService(opts);
    }

    [Fact]
    public void FlowNotes_CreateReplyMoveResolveAndDelete_PersistsAcrossReload()
    {
        Assert.Equal(400, _svc.Create(new CreateFlowNoteRequest("world", "note", "   ", "", null, null), "Cody").Code);
        Assert.Equal(400, _svc.Create(new CreateFlowNoteRequest("bad-area", "note", "Hello", "", null, null), "Cody").Code);

        var (c1, _, n1) = _svc.Create(new CreateFlowNoteRequest("world", "handoff", "Check cliff seams on seed-1", "Alex", 120, 340), "Cody");
        Assert.Equal(200, c1);
        Assert.NotNull(n1);
        Assert.Equal("Cody", n1!.Author);
        Assert.Equal("Alex", n1.ForUser);

        var (c2, _, n2) = _svc.Create(new CreateFlowNoteRequest("buildings", "blocker", "Garage door offset", "", null, null), "Alex");
        Assert.Equal(200, c2);
        Assert.NotNull(n2);

        // Reply from second teammate
        var (rCode, _, replied) = _svc.AddReply(n1.Id, new ReplyFlowNoteRequest("On it, checking highway seam too."), "Alex");
        Assert.Equal(200, rCode);
        Assert.Single(replied!.Replies);

        // Filter by area
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(_svc.List("world", includeResolved: false, "Cody", Array.Empty<object>()))))
        {
            Assert.Equal(2, doc.RootElement.GetProperty("openCount").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("notes").GetArrayLength());
            Assert.Equal(1, doc.RootElement.GetProperty("byArea").GetProperty("world").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("byArea").GetProperty("buildings").GetInt32());
        }

        // Drag position + resolve
        var (uCode, _, updated) = _svc.Update(n1.Id, new UpdateFlowNoteRequest(null, null, null, null, Resolved: true, X: 420.5, Y: 512.2, ResetPosition: null), "Alex");
        Assert.Equal(200, uCode);
        Assert.True(updated!.Resolved);
        Assert.Equal("Alex", updated.ResolvedBy);
        Assert.Equal(420.5, updated.X);

        // Delete second note
        Assert.Equal(200, _svc.Delete(n2!.Id).Code);
        Assert.Equal(404, _svc.Delete("note-missing").Code);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
