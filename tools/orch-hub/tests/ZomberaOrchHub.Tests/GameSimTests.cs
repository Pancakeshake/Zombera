using System.Text.Json;
using Xunit;
using ZomberaOrchHub.Security;
using ZomberaOrchHub.Services;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class GameSimTests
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
    public void FixedTickGameSim_IsDeterministicAcrossIdenticalRuns_AndSupportsPlayerAndOutbreak()
    {
        var repo = FindRepoRoot();
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "gamesim-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var viewer = new WorldViewerService(opts);
            var sceneDir = viewer.ResolveSeedSceneDir("seed-1");
            Assert.False(string.IsNullOrEmpty(sceneDir));

            var loaded = WorldSimSceneLoader.Load(Path.Combine(sceneDir!, "scene.json"), Path.Combine(sceneDir!, "terrain.bin"));
            var focusB = loaded.Buildings.First(b => b.Use.Equals("house", StringComparison.OrdinalIgnoreCase));

            var hostA = new GameSimWorldHost("seed-1", loaded);
            var hostB = new GameSimWorldHost("seed-1", loaded);

            var req = new GameSimStepRequest
            {
                Ticks = 10, FocusMode = "player", FocusX = focusB.X, FocusZ = focusB.Z,
                PlayerMoveX = 1f, PlayerMoveZ = 0f,
                CamX = focusB.X + 20f, CamY = focusB.Y + 45f, CamZ = focusB.Z + 20f,
                Outbreak = 0.55f, SetHour = 14.0f, AutoPeek = true
            };

            var fA = hostA.Step(req);
            var fB = hostB.Step(req);

            Assert.True(fA.Ok);
            Assert.Equal(10, fA.FixedTick);
            Assert.Equal(fA.StateHash, fB.StateHash);
            Assert.True(fA.Player.Active);
            Assert.True(fA.Player.X > focusB.X, "Expected virtual player to move along +X");
            Assert.True(fA.ZombiesActive > 0, "Expected outbreak scenario to populate zombies");
            Assert.True(fA.Stats.CarsActive > 0 && fA.Stats.PedsActive > 0);
            Assert.NotEmpty(fA.Systems);
            Assert.NotEmpty(fA.TacticalCells);
            Assert.NotEmpty(fA.Squad);
            Assert.True(fA.NavTriCount > 0, "Expected live ZNM2 NavMesh triangulation");

            // Squad order & formation command check
            var orderFrame = hostA.Step(new GameSimStepRequest
            {
                Ticks = 6, FocusMode = "player", FocusX = focusB.X, FocusZ = focusB.Z,
                CamX = focusB.X + 20f, CamY = focusB.Y + 45f, CamZ = focusB.Z + 20f,
                Outbreak = 0.55f, SquadOrder = "AttackMove", SquadFormation = "Line",
                SquadTargetX = focusB.X + 18f, SquadTargetZ = focusB.Z + 6f
            });
            Assert.Equal("Line", orderFrame.SquadFormation);
            Assert.All(orderFrame.Squad, m => Assert.Equal("AttackMove", m.Order));
            Assert.All(orderFrame.Pedestrians, p => Assert.True(p.Sex == "male" || p.Sex == "female"));
            Assert.All(orderFrame.Squad, s => Assert.True(s.Sex == "male" || s.Sex == "female"));
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }

    [Fact]
    public void MultiFloorIndoorSim_MatchesRealLayoutsSimulatesAllFloorsAndUsesStairsAndUmaSexes()
    {
        var repo = FindRepoRoot();
        var lib = IndoorLayoutLibrary.LoadFromDefaultPath(repo);
        Assert.True(lib.Count >= 90, $"Expected >=90 real layouts, got {lib.Count}");

        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "gamesim-mf-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var viewer = new WorldViewerService(opts);
            var sceneDir = viewer.ResolveSeedSceneDir("seed-1");
            Assert.False(string.IsNullOrEmpty(sceneDir));

            var loaded = WorldSimSceneLoader.Load(Path.Combine(sceneDir!, "scene.json"), Path.Combine(sceneDir!, "terrain.bin"));
            var host = new GameSimWorldHost("seed-1", loaded);

            // Find a real multi-storey building (e.g. apartment or multi-storey house)
            WorldSimBuildingMeta multiB = null;
            IndoorLayoutDef matchedLayout = null;
            foreach (var b in loaded.Buildings)
            {
                var l = lib.MatchForBuilding(b);
                if (l != null && l.Storeys >= 2 && l.Levels.Any(lv => lv.Stairs.Count > 0))
                {
                    multiB = b;
                    matchedLayout = l;
                    break;
                }
            }
            Assert.NotNull(multiB);
            Assert.NotNull(matchedLayout);

            var f1 = host.Step(new GameSimStepRequest
            {
                Ticks = 6, FocusMode = "camera", FocusX = multiB!.X, FocusZ = multiB.Z,
                CamX = multiB.X + 12f, CamY = multiB.Y + 18f, CamZ = multiB.Z + 12f,
                PinnedBuildingIdx = multiB.BuildingIdx, SetHour = 9.0f, AutoPeek = true
            });
            var peek = f1.PeekBuildings.FirstOrDefault(p => p.BuildingIdx == multiB.BuildingIdx);
            Assert.NotNull(peek);
            Assert.Equal(matchedLayout!.Name, peek!.LayoutName);
            Assert.Equal(matchedLayout.Storeys, peek.Storeys);
            Assert.NotNull(peek.Residents);
            Assert.True(peek.Residents!.Count >= matchedLayout.Storeys, "Expected residents simulated across all floors");

            var distinctFloors = peek.Residents.Select(r => r.Floor).Distinct().Count();
            Assert.True(distinctFloors >= 2, $"Expected residents on >=2 floors, got {distinctFloors}");
            Assert.Contains(peek.Residents, r => r.Sex == "male");
            Assert.Contains(peek.Residents, r => r.Sex == "female");
            Assert.Contains(peek.Residents, r => r.LocalY > 0.5f);

            // Advance sim across a time slot to verify stair traversal / Y updates
            var sawStairs = peek.Residents.Any(r => r.OnStairs);
            var f2 = host.Step(new GameSimStepRequest
            {
                Ticks = 18, FocusMode = "camera", FocusX = multiB.X, FocusZ = multiB.Z,
                CamX = multiB.X + 12f, CamY = multiB.Y + 18f, CamZ = multiB.Z + 12f,
                PinnedBuildingIdx = multiB.BuildingIdx, SetHour = 13.0f, AutoPeek = true
            });
            var peek2 = f2.PeekBuildings.First(p => p.BuildingIdx == multiB.BuildingIdx);
            sawStairs = sawStairs || peek2.Residents!.Any(r => r.OnStairs || r.Speed > 0.1f);
            Assert.True(sawStairs, "Expected multi-floor residents to walk rooms or traverse real stairs");
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }

    [Fact]
    public void GameSimService_AllSixParityGatesG1ToG6PassAndTuningRoundTrips()
    {
        var repo = FindRepoRoot();
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "gamesim-svc-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var viewer = new WorldViewerService(opts);
            var svc = new GameSimService(opts, viewer);

            var staticIdx = svc.ResolveAppFile("index.html");
            Assert.True(staticIdx.Ok);
            var traversal = svc.ResolveAppFile("../OrchTopBarNav.ps1");
            Assert.False(traversal.Ok);

            // Stylized + Military vehicle GLB catalog & asset serving check
            var vehCat = svc.ResolveVehicleGlb("catalog.json");
            Assert.True(vehCat.Ok, "Expected Stylized/Military vehicles catalog.json");
            var vehCar = svc.ResolveVehicleGlb("svp_car1.glb");
            Assert.True(vehCar.Ok, "Expected svp_car1.glb from Stylized Vehicles Pack");
            var vehMil = svc.ResolveVehicleGlb("mil_militarytruck1.glb");
            Assert.True(vehMil.Ok, "Expected mil_militarytruck1.glb from StylizedMilitaryVehiclesPack");
            var vehEsc = svc.ResolveVehicleGlb("../uma_male_animated.glb");
            Assert.False(vehEsc.Ok);

            var gatesJson = JsonSerializer.Serialize(svc.GetParityGates());
            using var gDoc = JsonDocument.Parse(gatesJson);
            Assert.True(gDoc.RootElement.GetProperty("ok").GetBoolean());
            var gates = gDoc.RootElement.GetProperty("gates");
            Assert.Equal(6, gates.GetArrayLength());
            foreach (var g in gates.EnumerateArray())
            {
                var id = g.GetProperty("id").GetString();
                var status = g.GetProperty("status").GetString();
                Assert.True(status == "pass", $"Gate {id} expected pass, got {status}: {g.GetProperty("detail").GetString()}");
            }

            var (code, body) = svc.SetTuning("seed-1", new GameSimTuning { CarRealDistMeters = 120f, MaxCars = 36 });
            Assert.Equal(200, code);
            using var tDoc = JsonDocument.Parse(JsonSerializer.Serialize(body));
            Assert.Equal(120f, tDoc.RootElement.GetProperty("tuning").GetProperty("CarRealDistMeters").GetSingle());
            Assert.False(string.IsNullOrEmpty(tDoc.RootElement.GetProperty("contentHash").GetString()));
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }

    [Fact]
    public void RoadAuditDrivabilityProbeRoadMeshAndReload_WorkEndToEnd()
    {
        var repo = FindRepoRoot();
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "gamesim-road-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var viewer = new WorldViewerService(opts);
            var packer = new WorldScenePacker(opts, viewer);
            var svc = new GameSimService(opts, viewer);

            var (stCode, stBody) = svc.GetSeedStamp("seed-1");
            Assert.Equal(200, stCode);
            using var stDoc = JsonDocument.Parse(JsonSerializer.Serialize(stBody));
            Assert.False(string.IsNullOrEmpty(stDoc.RootElement.GetProperty("stamp").GetString()));

            var (aCode, aBody) = svc.RunRoadAudit("seed-1", null, null, 900f);
            Assert.Equal(200, aCode);
            var audit = Assert.IsType<RoadAuditReport>(aBody);
            Assert.True(audit.TotalPolylines > 0 && audit.TotalSegments > 0 && audit.TotalLanes > 0);
            Assert.InRange(audit.HealthScore, 0, 100);

            var (pCode, pBody) = svc.RunRoadProbe("seed-1", audit.FocusX, audit.FocusZ, 680f, 800);
            Assert.Equal(200, pCode);
            var probe = Assert.IsType<RoadDrivabilityReport>(pBody);
            Assert.Equal(800, probe.TicksRun);
            Assert.True(probe.LaneCount > 0 && probe.PeakActiveCars > 0);
            Assert.InRange(probe.DrivabilityScore, 0, 100);

            var (mCode, bytes, tris, junctions, roads) = svc.BuildRoadMeshBinary("seed-1", audit.FocusX, audit.FocusZ, 850f);
            Assert.Equal(200, mCode);
            Assert.NotNull(bytes);
            Assert.True(bytes!.Length > 16 && bytes[0] == (byte)'Z' && bytes[1] == (byte)'R' && bytes[2] == (byte)'M' && bytes[3] == (byte)'1');
            Assert.True(tris > 100 && roads > 0, $"Expected real RoadMeshBuilder tris>100, got tris={tris}, junctions={junctions}, roads={roads}");

            var (rCode, rBody) = svc.ReloadSeed("seed-1", packer);
            Assert.Equal(200, rCode);
            using var rDoc = JsonDocument.Parse(JsonSerializer.Serialize(rBody));
            Assert.True(rDoc.RootElement.GetProperty("reloaded").GetBoolean());
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }
    }
}
