// ZomberaMain.SmokeTests.cs — Headless smoke self-test runner extracted from ZomberaMain.cs
// so core lifecycle stays well below 500 lines and G31-G41 parity lanes hook in with zero conflicts.

using System.Globalization;
using Godot;
using Zombera.GodotSpike.Crowd;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        private void RunHeadlessSmokeTestAndQuit()
        {
            for (var i = 0; i < 5; i++) StepSimulation(2);
            _landscaping.RunHeadlessSelfTest(_cityCenter);
            _fortifications.RunHeadlessSelfTest(_cityCenter);
            var s = GetPerfSnapshot();
            var coop = _coop.RunLoopbackSelfTest(_lastFrame);
            var rttText = coop.RttMs.ToString("F2", CultureInfo.InvariantCulture);
            GD.Print(
                $"[Coop] SelfTest={(coop.Ok ? "PASS" : "FAIL")} Backend={coop.Backend} " +
                $"SteamPresent={coop.SteamPresent} RttMs={rttText} SyncedEntities={coop.SyncedEntities}" +
                (coop.Ok ? "" : $" Error={coop.Error}"));
            var horde = GodotHordeStressBenchmark.Run(_worldScene, _cityCenter, ticksPerTier: 60);
            GD.Print(horde.FormatSmokeLine());
            var mega = _megaHorde.RunSmokeCheck(1500);
            GD.Print(mega.FormatSmokeLine());
            var outbreakTest = _outbreakHeatmap.RunSelfTest(_worldScene);
            GD.Print(outbreakTest.FormatSmokeLine());
            var saveTest = _worldSaveArchive.RunHeadlessSelfTest();
            GD.Print(saveTest.FormatSmokeLine());
            var minimapTest = _tacticalMinimap.RunHeadlessSelfTest();
            GD.Print(minimapTest.FormatSmokeLine());
            var compassTest = _compassBar.RunHeadlessSelfTest();
            GD.Print(compassTest.FormatSmokeLine());
            var combatFbOk = true;
            var unitBarsOk = true;
            if (_subsystems.GameplaySystem is GodotPlaytestController playtestCtrl)
            {
                var fbReport = playtestCtrl.RunCombatFeedbackSelfTest(_cityCenter);
                GD.Print(fbReport.FormatSmokeLine());
                combatFbOk = fbReport.Ok;
                var barsReport = playtestCtrl.RunUnitBarsSelfTest(_cityCenter);
                GD.Print(barsReport.FormatSmokeLine());
                unitBarsOk = barsReport.Ok;
            }
            var pathsTest = ZomberaWorldLocator.RunPathResolutionSelfTest(_paths);
            GD.Print(pathsTest.FormatSmokeLine());
            var streetCacheTest = GodotStreetscapeDiskCache.RunHeadlessSelfTest();
            GD.Print(streetCacheTest.FormatSmokeLine());
            var kitCacheTest = GodotKitAssignDiskCache.RunHeadlessSelfTest();
            GD.Print(kitCacheTest.FormatSmokeLine());
            var terrainFastTest = GodotTerrainFastBuild.RunHeadlessSelfTest();
            GD.Print(terrainFastTest.FormatSmokeLine());
            var roadCacheTest = GodotRoadMeshDiskCache.RunHeadlessSelfTest();
            GD.Print(roadCacheTest.FormatSmokeLine());
            var eventsTest = _worldEvents.RunHeadlessSelfTest();
            GD.Print(eventsTest.FormatSmokeLine());
            var diagTest = (_subsystems.GameplaySystem as GodotPlaytestController)?.DiagHelp.RunHeadlessSelfTest();
            if (diagTest != null) GD.Print(diagTest.FormatSmokeLine());
            var startsTest = GodotGameStartsLab.RunSmokeSelfTest(_worldScene, _paths.SeedLabel);
            GD.Print(startsTest.FormatSmokeLine());
            var redPenTest = GodotRedPenExporter.RunHeadlessSelfTest();
            GD.Print(redPenTest.FormatSmokeLine());
            var destructTest = _destruction.RunHeadlessSelfTest();
            GD.Print(destructTest.FormatSmokeLine());
            var lootTest = _worldLoot.RunHeadlessSelfTest();
            GD.Print(lootTest.FormatSmokeLine());
            var routeTest = _routeLandmarks.RunHeadlessSelfTest();
            GD.Print(routeTest.FormatSmokeLine());
            var mapRoutesTest = GodotSeedMapControl.RunHeadlessSelfTest(_paths?.RepoRoot ?? @"A:\Zombera", _paths?.SeedLabel ?? "wb-par-seed-1", _worldScene);
            GD.Print(mapRoutesTest.FormatSmokeLine());
            var wpTest = _waypoints.RunHeadlessSelfTest(); GD.Print(wpTest.FormatSmokeLine());
            var menuFxTest = GodotMainMenuView.RunHeadlessSelfTest(); GD.Print(menuFxTest.FormatSmokeLine());

            var allOk = coop.Ok && saveTest.Ok && minimapTest.Ok && compassTest.Ok && combatFbOk && unitBarsOk
                && pathsTest.Ok && streetCacheTest.Ok && kitCacheTest.Ok && terrainFastTest.Ok && roadCacheTest.Ok
                && eventsTest.Ok && destructTest.Ok && lootTest.Ok && routeTest.Ok && mapRoutesTest.Ok
                && wpTest.Ok && menuFxTest.Ok && (diagTest?.Ok != false) && startsTest.Ok && redPenTest.Ok;
            RunParitySmokeTests(ref allOk);

            GD.Print(
                $"[SMOKE_OK] Tick={s.FixedTick} StepMs={s.SimStepMs:F2} " +
                $"Buildings={s.Buildings} Kits={s.LoadedKits} RoadTris={s.RoadTris} " +
                $"Cars={s.Cars} VehGlbs={s.LoadedVehicleGlbs} Peds={s.Peds} Zombies={s.Zombies} " +
                $"Props={s.InteriorProps} Sockets={s.InteriorSockets} Jolt={s.JoltColliders} " +
                $"NavMs={s.LastNavBakeMs:F1} PlayerGlb={s.PlayerGlbLoaded}");
            _coop.Dispose();
            GetTree().Quit(allOk ? 0 : 1);
        }
    }
}
