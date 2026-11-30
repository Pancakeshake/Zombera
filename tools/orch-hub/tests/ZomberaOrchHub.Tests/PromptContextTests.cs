using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;

namespace ZomberaOrchHub.Tests;

public sealed class PromptContextTests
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
    public void PromptContextService_AutoDetectsAllSystemsHandlesLowConfidenceAndCrossSystemContext()
    {
        var repo = FindRepoRoot();
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "promptctx-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var cycles = new DevCycleMetricsService(opts);
            var claude = new ClaudeSessionReaderService();
            var svc = new PromptContextService(opts, cycles, claude);

            // 1. Orch Lab casual + Link PC / DeepSeek bridge
            var orchCtx = svc.BuildContext(new PromptContextRequest("auto", null, "I want to debug the orch lab"));
            Assert.True(orchCtx.Ok);
            Assert.Equal("high", orchCtx.Confidence);
            Assert.Equal("orch-dev", orchCtx.SystemId);
            Assert.Equal("orch-hub-dev", orchCtx.CycleId);
            Assert.Equal("antigravity:orch-lab", orchCtx.RecommendedTargetId);
            Assert.All(orchCtx.Files, f => Assert.False(f.Path.EndsWith('/')));
            Assert.DoesNotContain(orchCtx.Files, f => f.Path.Contains("DeepSeek", StringComparison.OrdinalIgnoreCase));

            // 2. Road QA merged inside Offline World Lab Parent -> recommends Game Sim + lists interacting subsystems
            var roadCtx = svc.BuildContext(new PromptContextRequest("auto", null, "Check floating roads in City_1 using road-audit and road-probe"));
            Assert.Equal("world", roadCtx.SystemId);
            Assert.Equal("offline-world-lab", roadCtx.CycleId);
            Assert.Equal("antigravity:game-sim", roadCtx.RecommendedTargetId);
            Assert.Contains("# System Context", roadCtx.PromptMarkdown);
            Assert.Contains("Interacting Subsystems", roadCtx.PromptMarkdown);

            // 3. Garment fit + Staged visual evidence + UMA Hold warning
            var charCtx = svc.BuildContext(new PromptContextRequest(
                "characters", "garment-fit", "Fix female shirt shell weight sums",
                StagedImages: [new PromptStagedImageDto("artifacts/orch/road-regression/seed-1-baseline/01_city_roads_overview.png", "overview.png", ["#1 [bug @ 42%, 51%]: check curb"])]));
            Assert.Equal("manual", charCtx.Confidence);
            Assert.Contains(charCtx.Conflicts, c => c.Detail.Contains("HOLD", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("# Attached Visual Evidence", charCtx.PromptMarkdown);
            Assert.Contains("#1 [bug @ 42%, 51%]: check curb", charCtx.PromptMarkdown);

            // 4. All newly added systems route cleanly
            Assert.Equal(("ui-audio", "audio-atmosphere"), Pair(svc.BuildContext(new(null, null, "Gunshot and zombie groan SFX are cutting off in AudioManager"))));
            Assert.Equal(("ui-audio", "ui-hud-creator"), Pair(svc.BuildContext(new(null, null, "Character creator hair color slider overlaps the confirm button"))));
            Assert.Equal(("survival", "inventory-crafting-save"), Pair(svc.BuildContext(new(null, null, "Player cannot craft bandages or drag items between backpack slots"))));
            Assert.Equal(("survival", "base-building"), Pair(svc.BuildContext(new(null, null, "Generator electricity grid stops powering turrets after saving and loading"))));
            Assert.Equal(("combat", "rts-combat-ai"), Pair(svc.BuildContext(new(null, null, "RTS squad members ignore attack-move orders and get stuck behind fences"))));
            Assert.Equal(("gamesim", "game-sim-parity"), Pair(svc.BuildContext(new(null, null, "Game Sim 3D fly-around drops below 30 FPS when 200 zombies spawn"))));
            Assert.Equal(("gamesim", "unity-playtest-qa"), Pair(svc.BuildContext(new(null, null, "Automated Unity playtest fails to spawn player on World.unity boot"))));
            Assert.Equal(("gamesim", "unity-playtest-qa"), Pair(svc.BuildContext(new(null, null, "everything is pink in unity"))));
            Assert.Equal(("characters", "uma-item-pipeline"), Pair(svc.BuildContext(new(null, null, "ItemPipelineWindow failed to build UMA clothing wrapper and ItemsCatalogBuildTool"))));
            Assert.Equal(("characters", "garment-fit"), Pair(svc.BuildContext(new(null, null, "Quad Remesher broke the jacket topology in the fitting blender"))));
            Assert.Equal(("buildings", "house-generator"), Pair(svc.BuildContext(new(null, null, "Modular building generator hospital roof correction failed"))));
            Assert.Equal(("world", "unity-world-build"), Pair(svc.BuildContext(new(null, null, "WorldPipelineFullRun stage failed in CityPipeline"))));
            Assert.Equal(("world", "offline-world-lab"), Pair(svc.BuildContext(new(null, null, "RoadMeshBuilder.Geometry.cs threw IndexOutOfRangeException on junction 42"))));
            var worker = svc.BuildContext(new(null, null, "OrchActionWorker.ps1 stale cache reverting usage/index.html"));
            Assert.Equal(("orch-dev", "orch-hub-dev"), Pair(worker));
            Assert.Contains(worker.Files, f => f.Path.EndsWith("OrchActionWorker.ps1", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(("ui-audio", "audio-atmosphere"), Pair(svc.BuildContext(new(null, null, "SfxBus: AudioSource voice limit exceeded during horde"))));
            Assert.Equal(("props", "prop-bakery"), Pair(svc.BuildContext(new(null, null, "Do not use Quad Remesher on props — bake the dining chair"))));
            Assert.Equal(("ui-audio", "ui-hud-creator"), Pair(svc.BuildContext(new(null, null, "NPC dialogue window closes when pressing Escape"))));

            // 5. Low-confidence vague task -> flags "low" instead of silently dumping World Gen files
            var vague = svc.BuildContext(new PromptContextRequest("auto", null, "fix the lag"));
            Assert.Equal("low", vague.Confidence);
            Assert.Empty(vague.Files);
            Assert.False(string.IsNullOrWhiteSpace(vague.LowConfidenceReason));
            Assert.Contains("Low Confidence", vague.PromptMarkdown);

            // 6. Cross-system task -> populates SecondarySystems and renders # Interacting Secondary System
            var cross = svc.BuildContext(new PromptContextRequest("auto", null, "Zombies clip through the stairs inside two-story modular houses"));
            Assert.NotEmpty(cross.SecondarySystems);
            Assert.Contains("# Interacting Secondary System", cross.PromptMarkdown);

            // 7. Negated task -> does not trigger phantom road/world secondary match
            var neg = svc.BuildContext(new PromptContextRequest("auto", null, "Not a road bug — fix the Prompt Builder modal scrolling in Orch Hub"));
            Assert.Equal("orch-dev", neg.SystemId);
            Assert.Empty(neg.SecondarySystems);

            // 8. Guardrails keep "Never" prefix and zero turntable noise
            var prop = svc.BuildContext(new PromptContextRequest(null, null, "Convert and bake the new sofa and dining table props under 1000 tris"));
            Assert.Equal("prop-bakery", prop.CycleId);
            Assert.DoesNotContain(prop.Files, f => f.Path.Contains("turntable", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("Never write", prop.PromptMarkdown);
            Assert.NotEmpty(svc.GetRecentImages(10));
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }

    private static (string, string) Pair(PromptContextResultDto r) => (r.SystemId, r.CycleId);
}
