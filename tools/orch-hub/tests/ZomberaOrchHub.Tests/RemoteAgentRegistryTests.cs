using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class RemoteAgentRegistryTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly HubOptions _options;

    public RemoteAgentRegistryTests()
    {
        _tempRoot = Path.Combine(@"A:\ZomberaTemp\ps-temp", "hub-remote-agents-" + Guid.NewGuid().ToString("N")[..8]);
        var repo = Path.Combine(_tempRoot, "repo");
        var state = Path.Combine(_tempRoot, "state");
        Directory.CreateDirectory(repo);
        Directory.CreateDirectory(state);
        _options = HubOptions.LoadOrCreate(repo, state);
        _options.Config.HostDisplayName = "Cody";
    }

    [Fact]
    public void RemotePeerReport_MergesWithHostTrees_TagsOwners_AndPersistsAcrossReload()
    {
        var registry = new RemoteAgentRegistryService(_options);
        var localTrees = new List<ClaudeTreeNode>
        {
            new(
                "local_1", "cli_1", "2d/3d offline World Builder Lab", "", "in_progress", "Running", true,
                12, "2026-11-26T09:00:00Z", "building seed-1", "", "Bash: dotnet run",
                [], [], [])
        };

        var (nodeId, tCount, sCount) = registry.UpsertReport(new RemoteAgentReportRequest
        {
            Owner = "Eve",
            MachineName = "EVE-WORKSTATION",
            DetectedAgents = ["Claude", "Antigravity"],
            Trees =
            [
                new RemoteTreeInput
                {
                    SessionId = "local_eve_1",
                    Title = "Character Combat Polish",
                    Provider = "claude",
                    Status = "Running",
                    StatusCategory = "in_progress",
                    Running = true,
                    Doing = "tuning melee hitstop",
                    Children =
                    [
                        new RemoteTreeInput
                        {
                            SessionId = "local_eve_sub",
                            Title = "Zombie stagger anims",
                            Provider = "claude",
                            Status = "Running",
                            Running = true,
                            Doing = "checking UAL1 clips",
                            Subagents =
                            [
                                new RemoteSubagentInput
                                {
                                    Id = "sub1",
                                    Description = "Scan animator controller",
                                    AgentType = "Explore",
                                    Model = "sonnet",
                                    Running = true,
                                    Doing = "Read: ZombieAnimator.cs"
                                }
                            ]
                        }
                    ]
                }
            ],
            Sessions =
            [
                new RemoteSessionInput
                {
                    Id = "agy_1",
                    Title = "UI HUD tweaks",
                    Provider = "antigravity",
                    Status = "Running",
                    Running = true,
                    Summary = "editing inventory layout"
                }
            ]
        }, fallbackOwner: "Teammate", remoteIp: "192.168.50.44");

        Assert.Equal("eve-eve-workstation", nodeId);
        Assert.Equal(1, tCount);
        Assert.Equal(1, sCount);

        var merged = registry.BuildMergedTrees(localTrees);
        Assert.Equal(2, merged.Count);
        Assert.Equal("Cody", merged[0].Owner);
        Assert.False(merged[0].IsRemote);

        var eveLead = merged[1];
        Assert.Equal("Eve", eveLead.Owner);
        Assert.Equal("EVE-WORKSTATION", eveLead.Machine);
        Assert.True(eveLead.IsRemote);
        Assert.StartsWith("remote:eve-eve-workstation:", eveLead.SessionId);
        Assert.Single(eveLead.Children);
        Assert.Equal("Eve", eveLead.Children[0].Owner);
        Assert.Single(eveLead.Children[0].Subagents);
        Assert.Equal("Eve", eveLead.Children[0].Subagents[0].Owner);

        var peers = registry.GetPeers(localTreeCount: 1, localActiveChats: 1);
        Assert.Equal(2, peers.Count);
        Assert.True(peers[0].IsHost);
        Assert.Equal("Cody", peers[0].Owner);
        Assert.False(peers[1].IsHost);
        Assert.Equal("Eve", peers[1].Owner);
        Assert.True(peers[1].Online);

        // Reload from persisted disk state
        var reloaded = new RemoteAgentRegistryService(_options);
        Assert.Equal(2, reloaded.BuildMergedTrees(localTrees).Count);
        Assert.True(reloaded.RemovePeer(nodeId));
        Assert.Single(reloaded.BuildMergedTrees(localTrees));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true); } catch { }
    }
}
