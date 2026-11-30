using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.Web.Endpoints;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class WorldSimTests
{
    private static readonly string RepoRoot = FindRepoRoot();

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
    public void VehicleAssetsResolveRealZomberaLod2FbxAndTextures()
    {
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "worldsim-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: RepoRoot, stateRootOverride: stateDir);
            var viewer = new WorldViewerService(opts);
            var sim = new WorldSimService(opts, viewer);

            foreach (var kind in new[] { "sedan", "white_ute", "black_jeep", "white_jeep", "police", "harley" })
            {
                var fbx = sim.ResolveVehicleAsset(kind, "fbx");
                Assert.True(fbx.Ok, $"Expected {kind} FBX to resolve");
                Assert.True(File.Exists(fbx.FilePath));

                var tex = sim.ResolveVehicleAsset(kind, "texture");
                Assert.True(tex.Ok, $"Expected {kind} BaseColor texture to resolve");
                Assert.True(File.Exists(tex.FilePath));
            }
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }

    [Fact]
    public void VehicleGlbEndpointAliases_ResolveRealCivilianGlbsWithZero404s()
    {
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "worldsim-glb-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: RepoRoot, stateRootOverride: stateDir);
            var viewer = new WorldViewerService(opts);
            var gameSim = new GameSimService(opts, viewer);

            foreach (var requested in new[] { "svp_sedan.glb", "svp_pickup.glb", "svp_van.glb", "svp_jeep1.glb" })
            {
                var mapped = GameSimEndpoints.ResolveVehicleGlbAlias(requested);
                var res = gameSim.ResolveVehicleGlb(mapped);
                Assert.True(res.Ok, $"Expected {requested} (mapped -> {mapped}) to resolve 200 OK, got {res.StatusCode}: {res.Error}");
                Assert.Equal("model/gltf-binary", res.Mime);
                Assert.True(File.Exists(res.FilePath), $"Expected GLB file to exist at {res.FilePath}");
            }

            var catalog = gameSim.ResolveVehicleGlb(GameSimEndpoints.ResolveVehicleGlbAlias("catalog.json"));
            Assert.True(catalog.Ok, "Expected catalog.json to resolve 200 OK");
            Assert.Equal("application/json; charset=utf-8", catalog.Mime);
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }

    [Fact]
    public void RealSeedSimulationRunsTrafficPedestriansDistanceLodAndIndoorStates()
    {
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "worldsim-test2-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: RepoRoot, stateRootOverride: stateDir);
            var viewer = new WorldViewerService(opts);
            var sceneDir = viewer.ResolveSeedSceneDir("seed-1");
            Assert.False(string.IsNullOrEmpty(sceneDir), $"Expected seed-1 scene under {RepoRoot}");

            var loaded = WorldSimSceneLoader.Load(Path.Combine(sceneDir, "scene.json"), Path.Combine(sceneDir, "terrain.bin"));
            Assert.True(loaded.Polylines.Count > 50, "Expected road polylines");
            Assert.True(loaded.TotalResidents > 100, "Expected generated population residents");

            var engine = new WorldSimEngine("seed-1", loaded);
            var focusB = loaded.Buildings.First(b => b.Use.Equals("house", StringComparison.OrdinalIgnoreCase));

            // 1. Aerial view (260m high) -> cars/peds render as placeholders, buildings stay data-only
            var highFrame = engine.Step(new WorldSimStepRequest
            {
                Dt = 0.1f, FocusX = focusB.X, FocusZ = focusB.Z,
                CamX = focusB.X, CamY = focusB.Y + 260f, CamZ = focusB.Z + 120f,
                SimSpeed = 1f, SetHour = 9.0f, CarRealDist = 95f, PedRealDist = 55f, PeekDist = 58f, AutoPeek = true
            });
            Assert.True(highFrame.Ok);
            Assert.True(highFrame.Stats.LaneCount > 20, "Expected real welded traffic lanes around focus");
            Assert.True(highFrame.Stats.SidewalkCount > 20, "Expected real sidewalk paths around focus");
            Assert.True(highFrame.Stats.CarsActive > 0, "Expected active traffic cars from TrafficSimulation");
            Assert.True(highFrame.Stats.PedsActive > 0, "Expected active pedestrians from CrowdSimulation");
            Assert.Equal(0, highFrame.Stats.CarsReal);
            Assert.True(highFrame.Stats.CarsProxy > 0, "Expected far cars rendered as placeholders");
            Assert.Equal(0, highFrame.Stats.PedsReal);
            Assert.True(highFrame.Stats.PedsProxy > 0, "Expected far pedestrians rendered as placeholders");
            Assert.Equal(0, highFrame.Stats.BuildingsInteriorLive);

            // 2. Street-level close view -> close buildings materialize live interior residents
            var closeFrame = engine.Step(new WorldSimStepRequest
            {
                Dt = 0.1f, FocusX = focusB.X, FocusZ = focusB.Z,
                CamX = focusB.X + 12f, CamY = focusB.Y + 14f, CamZ = focusB.Z + 12f,
                SimSpeed = 1f, SetHour = 19.0f, CarRealDist = 140f, PedRealDist = 95f, PeekDist = 65f, AutoPeek = true
            });
            Assert.True(closeFrame.Stats.BuildingsInteriorLive > 0, "Expected close buildings to materialize interior residents");
            Assert.Contains(closeFrame.PeekBuildings, b => b.Residents != null && b.Residents.Count > 0);

            // 3. Night-time check (02:00) -> majority of indoor residents sleeping in bed
            var nightFrame = engine.Step(new WorldSimStepRequest
            {
                Dt = 0.1f, FocusX = focusB.X, FocusZ = focusB.Z,
                CamX = focusB.X, CamY = focusB.Y + 120f, CamZ = focusB.Z,
                SimSpeed = 1f, SetHour = 2.0f
            });
            Assert.True(nightFrame.Stats.ActivityCounts["sleeping"] > nightFrame.Stats.ActivityCounts["working"]);
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }
}
