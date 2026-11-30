using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class DevCycleMetricsTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Assets")) && Directory.Exists(Path.Combine(dir.FullName, "tools")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return @"A:\Zombera";
    }

    [Fact]
    public void DevCycleMetricsService_BuildsGameSystemsCyclesWithStepAndLoopSpeeds()
    {
        var repo = FindRepoRoot();
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "devcycles-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var svc = new DevCycleMetricsService(opts);
            var snap = svc.GetSnapshot(forceRefresh: true);

            Assert.True(snap.Ok);
            Assert.Equal("2.5s", DevCycleMetricsService.FormatDuration(2.5));
            Assert.Equal("2.8m", DevCycleMetricsService.FormatDuration(165));
            Assert.Equal("15m", DevCycleMetricsService.FormatDuration(900));
            Assert.Equal(9, snap.Systems.Length);
            Assert.Equal(18, snap.Cycles.Length);

            var sysIds = snap.Systems.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var c in snap.Cycles)
            {
                Assert.Contains(c.SystemId, sysIds);
                Assert.True(c.Steps.Length >= 3, $"Cycle {c.Id} should have >=3 steps");
                Assert.True(c.AvgLoopSec > 0, $"Cycle {c.Id} should have positive AvgLoopSec");
                Assert.False(string.IsNullOrWhiteSpace(c.LoopSpeedText));
                Assert.Contains(c.Steps, s => s.Kind == "ai-chats");
                Assert.Contains(c.Steps, s => s.LoopsBack);
            }

            // Offline 2D/3D World Lab is the parent cycle containing interacting subsystems + merged measured Road QA gate
            var worldLab = snap.Cycles.First(c => c.Id == "offline-world-lab");
            Assert.NotNull(worldLab.SubSystems);
            Assert.True(worldLab.SubSystems!.Length >= 5, "Expected >=5 interacting World Builder subsystems on offline-world-lab");
            Assert.Contains(worldLab.SubSystems, s => s.Contains("Road QA", StringComparison.OrdinalIgnoreCase));
            Assert.True(worldLab.Measured && worldLab.SampleCount >= 1, "Expected measured Road QA / wb-par metrics on offline-world-lab");

            // Dedicated Unity Main Tools (World Builder, Modular Building Generator, UMA & Item Pipeline) + Game Sim/Gameplay cycles
            Assert.Contains(snap.Cycles, c => c.Id == "uma-item-pipeline" && c.SystemId == "characters");
            Assert.Contains(snap.Cycles, c => c.Id == "house-generator" && c.Name.Contains("Modular Building Generator"));
            Assert.Contains(snap.Cycles, c => c.Id == "garment-fit" && c.Name.Contains("Quad Remesher"));
            Assert.Contains(snap.Cycles, c => c.Id == "prop-bakery" && c.Name.Contains("No QR"));
            Assert.Contains(snap.Cycles, c => c.Id == "game-sim-parity" && c.SystemId == "gamesim");
            Assert.Contains(snap.Cycles, c => c.Id == "unity-playtest-qa" && c.SystemId == "gamesim");
            Assert.Contains(snap.Cycles, c => c.Id == "rts-combat-ai" && c.SystemId == "combat");
            Assert.Contains(snap.Cycles, c => c.Id == "base-building" && c.SystemId == "survival");
            Assert.Contains(snap.Cycles, c => c.Id == "inventory-crafting-save" && c.SystemId == "survival");
            Assert.Contains(snap.Cycles, c => c.Id == "ui-hud-creator" && c.SystemId == "ui-audio");
            Assert.Contains(snap.Cycles, c => c.Id == "audio-atmosphere" && c.SystemId == "ui-audio");

            var world = snap.Cycles.First(c => c.Id == "unity-world-build");
            Assert.True(world.AvgLoopSec > 60, "Expected positive Unity full-world build cycle duration");
            var props = snap.Cycles.First(c => c.Id == "prop-bakery");
            Assert.True(props.Measured && props.SampleCount >= 1, "Expected measured prop bakery stats from convert-progress.json");
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }
}
