// GodotGameStartsLab.cs — Automated 96-combination Game Starts Verification Lab
// (6 scenarios x 4 wealth tiers x 4 living locations = 96 combos, 10 assertions each = 960 checks).
// Writes report.json + REPORT.md and exposes a fast headless self-test for --smoke-test.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Zombera.World.Population;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GameStartComboReport
    {
        public string ComboKey { get; set; } = "";
        public bool Passed { get; set; }
        public int AssertionsPassed { get; set; }
        public int AssertionsTotal { get; set; } = 10;
        public List<string> Failures { get; set; } = new();
        public ResolvedGameStart Start { get; set; }
    }

    public sealed class GameStartLocationSummary
    {
        public int LocationIndex { get; set; }
        public string LocationLabel { get; set; } = "";
        public string DistrictZone { get; set; } = "";
        public string TownName { get; set; } = "";
        public float AnchorX { get; set; }
        public float AnchorZ { get; set; }
        public int Density80m { get; set; }
    }

    public sealed class GameStartsLabReport
    {
        public bool Ok { get; set; }
        public string SeedLabel { get; set; } = "";
        public string GeneratedUtc { get; set; } = "";
        public int BuildingsInScene { get; set; }
        public int CombosPassed { get; set; }
        public int CombosTotal { get; set; } = 96;
        public int AssertionsPassed { get; set; }
        public int AssertionsTotal { get; set; } = 960;
        public int DistinctLocations { get; set; }
        public float MinPairwiseLocationDistM { get; set; }
        public bool WealthGatePassed { get; set; }
        public int CatalogTownCount { get; set; }
        public int CatalogPropertyCount { get; set; }
        public List<string> WealthGateFailures { get; set; } = new();
        public long ElapsedMs { get; set; }
        public List<GameStartLocationSummary> Locations { get; set; } = new();
        public List<GameStartComboReport> Combos { get; set; } = new();
    }

    public sealed record GameStartsLabSelfTestResult(
        bool Ok, int CombosPassed, int CombosTotal, int AssertionsPassed, int AssertionsTotal, int DistinctLocations, long ElapsedMs)
    {
        public string FormatSmokeLine() =>
            $"[GameStartsLab] SelfTest={(Ok ? "PASS" : "FAIL")} Combos={CombosPassed}/{CombosTotal} " +
            $"Assertions={AssertionsPassed}/{AssertionsTotal} DistinctLocations={DistinctLocations} ElapsedMs={ElapsedMs}";
    }

    public static class GodotGameStartsLab
    {
        public const string DefaultOutputDir = @"A:\Zombera\artifacts\godot-factory\game-starts-lab";
        private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true };
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };

        public static GameStartsLabSelfTestResult RunSmokeSelfTest(LoadedWorldSimScene scene, string seedLabel = "wb-par-seed-1")
        {
            var rep = EvaluateAll96Combos(scene, seedLabel);
            return new GameStartsLabSelfTestResult(
                rep.Ok, rep.CombosPassed, rep.CombosTotal, rep.AssertionsPassed, rep.AssertionsTotal, rep.DistinctLocations, rep.ElapsedMs);
        }

        public static GameStartsLabReport RunAndWriteReports(LoadedWorldSimScene scene, string outputDir, string seedLabel)
        {
            var dir = string.IsNullOrWhiteSpace(outputDir) ? DefaultOutputDir : outputDir;
            Directory.CreateDirectory(dir);

            var report = EvaluateAll96Combos(scene, seedLabel);
            File.WriteAllText(Path.Combine(dir, "report.json"), JsonSerializer.Serialize(report, WriteOpts));
            File.WriteAllText(Path.Combine(dir, "REPORT.md"), BuildMarkdownReport(report));
            return report;
        }

        public static GameStartsLabReport EvaluateAll96Combos(LoadedWorldSimScene scene, string seedLabel)
        {
            var sw = Stopwatch.StartNew();
            var index = new GameStartDistrictIndex(scene);
            var report = new GameStartsLabReport
            {
                SeedLabel = string.IsNullOrWhiteSpace(seedLabel) ? "wb-par-seed-1" : seedLabel,
                GeneratedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"),
                BuildingsInScene = scene?.Buildings?.Count ?? 0,
                CombosTotal = 96,
                AssertionsTotal = 960
            };

            var resolvedGrid = new ResolvedGameStart[6, 4, 4];
            for (var s = 0; s < 6; s++)
                for (var w = 0; w < 4; w++)
                    for (var l = 0; l < 4; l++)
                    {
                        var cfg = GodotGameStartContract.BuildConfigForCombo(s, w, l);
                        resolvedGrid[s, w, l] = GodotGameStartContract.Resolve(cfg, scene, index);
                    }

            PopulateLocationSummary(report, index, resolvedGrid);

            for (var s = 0; s < 6; s++)
                for (var w = 0; w < 4; w++)
                    for (var l = 0; l < 4; l++)
                    {
                        var comboRep = VerifyCombo(resolvedGrid, index, s, w, l);
                        report.Combos.Add(comboRep);
                        report.AssertionsPassed += comboRep.AssertionsPassed;
                        if (comboRep.Passed) report.CombosPassed++;
                    }

            report.WealthGatePassed = RunWealthGateSelfTest(
                scene, report.SeedLabel, index, out var gateFailures, out var townCount, out var propCount);
            report.CatalogTownCount = townCount;
            report.CatalogPropertyCount = propCount;
            report.WealthGateFailures = gateFailures;

            sw.Stop();
            report.ElapsedMs = sw.ElapsedMilliseconds;
            report.Ok = report.CombosPassed == 96 && report.AssertionsPassed == 960
                && report.DistinctLocations == 4 && report.WealthGatePassed;
            return report;
        }

        public static bool RunWealthGateSelfTest(
            LoadedWorldSimScene scene, string seedLabel, GameStartDistrictIndex index,
            out List<string> failures, out int townCount, out int propertyCount)
        {
            failures = new List<string>();
            var testScene = scene?.Buildings != null && scene.Buildings.Count > 0 ? scene : BuildSyntheticCatalogScene();
            var testIndex = ReferenceEquals(testScene, scene) ? index : null;
            var catalog = GodotGameStartPropertyCatalog.BuildFromScene(testScene, seedLabel, testIndex);
            townCount = catalog.Towns.Count;
            propertyCount = catalog.TotalProperties;

            if (townCount < 1 || propertyCount < 3)
            {
                failures.Add($"CatalogEmpty: towns={townCount} props={propertyCount}");
                return false;
            }
            VerifyTownNamesClean(catalog, failures);
            var targetTown = FindTownWithAllThreeTiers(catalog, out var t1, out var t2, out var t3);
            if (targetTown == null)
            {
                failures.Add("TierVarietyMissing: no town had all 3 wealth tiers");
                return false;
            }
            VerifyAppraisalBounds(t1, t2, t3, failures);
            VerifyWealthGateRules(targetTown, t1, t2, t3, failures);
            VerifyCatalogDeterminism(testScene, seedLabel, testIndex, catalog, failures);
            return failures.Count == 0;
        }

        private static void VerifyTownNamesClean(GameStartPropertyCatalog catalog, List<string> failures)
        {
            for (var i = 0; i < catalog.Towns.Count; i++)
            {
                var name = catalog.Towns[i].Name;
                if (!GodotGameStartPropertyCatalog.IsCleanHumanTownName(name))
                    failures.Add($"UncleanTownName: '{name}'");
            }
        }

        private static GameStartTownEntry FindTownWithAllThreeTiers(
            GameStartPropertyCatalog catalog, out GameStartPropertyEntry t1, out GameStartPropertyEntry t2, out GameStartPropertyEntry t3)
        {
            t1 = null; t2 = null; t3 = null;
            for (var i = 0; i < catalog.Towns.Count; i++)
            {
                var town = catalog.Towns[i];
                GameStartPropertyEntry a = null, b = null, c = null;
                for (var p = 0; p < town.Properties.Count; p++)
                {
                    var prop = town.Properties[p];
                    if (prop.RequiredWealthTier == 1 && a == null) a = prop;
                    else if (prop.RequiredWealthTier == 2 && b == null) b = prop;
                    else if (prop.RequiredWealthTier == 3 && c == null) c = prop;
                }
                if (a != null && b != null && c != null) { t1 = a; t2 = b; t3 = c; return town; }
            }
            return null;
        }

        private static void VerifyAppraisalBounds(
            GameStartPropertyEntry t1, GameStartPropertyEntry t2, GameStartPropertyEntry t3, List<string> failures)
        {
            if (t1.AppraisedValueUsd > 220000) failures.Add($"Tier1OverBudget: {t1.AppraisedValueUsd}");
            if (t2.AppraisedValueUsd < 225000 || t2.AppraisedValueUsd > 480000) failures.Add($"Tier2OutOfRange: {t2.AppraisedValueUsd}");
            if (t3.AppraisedValueUsd < 485000) failures.Add($"Tier3UnderEstateMin: {t3.AppraisedValueUsd}");
        }

        private static void VerifyWealthGateRules(
            GameStartTownEntry town, GameStartPropertyEntry t1, GameStartPropertyEntry t2, GameStartPropertyEntry t3, List<string> failures)
        {
            VerifyDestituteGate(town, t1, t2, t3, failures);
            VerifyWorkingClassGate(town, t1, t2, t3, failures);
            VerifyMiddleAndAffluentGates(t1, t2, t3, failures);
        }

        private static void VerifyDestituteGate(
            GameStartTownEntry town, GameStartPropertyEntry t1, GameStartPropertyEntry t2, GameStartPropertyEntry t3, List<string> failures)
        {
            if (t1.IsEligibleForWealth(0) || t2.IsEligibleForWealth(0) || t3.IsEligibleForWealth(0))
                failures.Add("DestituteEligibleProperty");
            if (GodotGameStartPropertyCatalog.PickBestPropertyForTown(town, 0) != null)
                failures.Add("DestitutePickedProperty");
            var destCfg = GodotGameStartContract.BuildConfigForProperty(0, 0, town.Name, t1.BuildingIndex);
            var destSpec = GodotGameStartContract.BuildContractSpec(destCfg);
            if (destSpec.SelectedBuildingIndex != -1 || !string.Equals(destSpec.SelectedTownName, town.Name, StringComparison.Ordinal))
                failures.Add($"DestituteContractMismatch: idx={destSpec.SelectedBuildingIndex} town='{destSpec.SelectedTownName}'");
        }

        private static void VerifyWorkingClassGate(
            GameStartTownEntry town, GameStartPropertyEntry t1, GameStartPropertyEntry t2, GameStartPropertyEntry t3, List<string> failures)
        {
            if (!t1.IsEligibleForWealth(1) || t2.IsEligibleForWealth(1) || t3.IsEligibleForWealth(1))
                failures.Add("WorkingClassGateMatrixFailed");
            var workCfg = GodotGameStartContract.BuildConfigForCombo(0, 1, 0);
            if (!GodotGameStartContract.TrySelectPropertyForConfig(workCfg, t1, out _))
                failures.Add("WorkingClassRejectedTier1");
            if (GodotGameStartContract.TrySelectPropertyForConfig(workCfg, t3, out var estHint) || string.IsNullOrWhiteSpace(estHint))
                failures.Add("WorkingClassAllowedEstate");
            var workSpec = GodotGameStartContract.BuildContractSpec(workCfg);
            if (workSpec.SelectedBuildingIndex != t1.BuildingIndex || workSpec.SelectedTownName != town.Name)
                failures.Add($"WorkingClassContractMismatch: idx={workSpec.SelectedBuildingIndex} want={t1.BuildingIndex}");
        }

        private static void VerifyMiddleAndAffluentGates(
            GameStartPropertyEntry t1, GameStartPropertyEntry t2, GameStartPropertyEntry t3, List<string> failures)
        {
            if (!t1.IsEligibleForWealth(2) || !t2.IsEligibleForWealth(2) || t3.IsEligibleForWealth(2))
                failures.Add("MiddleClassGateMatrixFailed");
            var midCfg = GodotGameStartContract.BuildConfigForCombo(0, 2, 0);
            if (!GodotGameStartContract.TrySelectPropertyForConfig(midCfg, t2, out _)
                || GodotGameStartContract.TrySelectPropertyForConfig(midCfg, t3, out _))
                failures.Add("MiddleClassSelectionGateFailed");
            if (!t1.IsEligibleForWealth(3) || !t2.IsEligibleForWealth(3) || !t3.IsEligibleForWealth(3))
                failures.Add("AffluentGateMatrixFailed");
            var affCfg = GodotGameStartContract.BuildConfigForCombo(0, 3, 0);
            if (!GodotGameStartContract.TrySelectPropertyForConfig(affCfg, t3, out _))
                failures.Add("AffluentRejectedEstate");
            if (GodotGameStartContract.BuildContractSpec(affCfg).SelectedBuildingIndex != t3.BuildingIndex)
                failures.Add("AffluentContractMismatch");
        }

        private static void VerifyCatalogDeterminism(
            LoadedWorldSimScene scene, string seedLabel, GameStartDistrictIndex index,
            GameStartPropertyCatalog first, List<string> failures)
        {
            var second = GodotGameStartPropertyCatalog.BuildFromScene(scene, seedLabel, index);
            if (second.Towns.Count != first.Towns.Count || second.TotalProperties != first.TotalProperties
                || second.Towns[0].Name != first.Towns[0].Name
                || second.Towns[0].Properties[0].BuildingIndex != first.Towns[0].Properties[0].BuildingIndex
                || second.Towns[0].Properties[0].AppraisedValueUsd != first.Towns[0].Properties[0].AppraisedValueUsd)
                failures.Add("CatalogNonDeterministic");
        }

        private static LoadedWorldSimScene BuildSyntheticCatalogScene()
        {
            var bldgs = new List<WorldSimBuildingMeta>(12);
            var indices = new int[12];
            for (var i = 0; i < 12; i++)
            {
                var tier = i % 3;
                var w = tier == 0 ? 8f : (tier == 1 ? 13f : 18f);
                var d = tier == 0 ? 8f : (tier == 1 ? 12f : 16f);
                var h = tier == 0 ? 4.0f : (tier == 1 ? 7.2f : 10.6f);
                bldgs.Add(new WorldSimBuildingMeta
                {
                    BuildingIdx = i, X = 1000f + i * 55f, Y = 10f, Z = 1000f + (i % 4) * 55f,
                    Width = w, Depth = d, Height = h, Use = "house", Kind = HouseKind.Residential,
                    SettlementId = "spatial-84", SettlementName = "spatial-84"
                });
                indices[i] = i;
            }
            return new LoadedWorldSimScene
            {
                Seed = 1,
                Buildings = bldgs,
                Cities = new List<CityPopRuntime>
                {
                    new()
                    {
                        Settlement = new SettlementRecord { Id = "spatial-84", Name = "spatial-84", Named = true, CenterX = 1200f, CenterZ = 1080f },
                        BuildingIndices = indices,
                        ResidentCount = 480
                    }
                }
            };
        }

        private static GameStartComboReport VerifyCombo(
            ResolvedGameStart[,,] grid, GameStartDistrictIndex index, int sIdx, int wIdx, int lIdx)
        {
            var start = grid[sIdx, wIdx, lIdx];
            var scen = GodotGameStartContract.Scenarios[sIdx];
            var wealth = GodotGameStartContract.WealthTiers[wIdx];
            var rep = new GameStartComboReport { ComboKey = start.ComboKey, Start = start, AssertionsTotal = 10 };

            Check(rep, start.SquadCount == scen.SquadCount && start.HasDogCompanion == scen.HasDog,
                $"SquadCountMatch: got {start.SquadCount}/K9={start.HasDogCompanion}, want {scen.SquadCount}/K9={scen.HasDog}");
            Check(rep, start.StartingCash == wealth.Cash, $"CashMatch: got ${start.StartingCash}, want ${wealth.Cash}");
            var homeOk = !wealth.OwnsHome
                ? (!start.OwnsHome && start.OwnedBuildingIndex == -1)
                : (start.OwnsHome && start.OwnedBuildingIndex >= 0 && start.OwnedBuildingWidth > 1f && start.OwnedBuildingDepth > 1f);
            Check(rep, homeOk, $"HomeOwnershipMatch: owns={start.OwnsHome} idx={start.OwnedBuildingIndex}");
            Check(rep, VerifyDistinctFromOtherLocations(grid, sIdx, wIdx, lIdx, out var minDistOther),
                $"LocationZoneMatch: minDist={minDistOther:F1}m (need >= 80m)");
            var vehSpecOk = start.VehicleCount == wealth.VehicleCount && start.OwnedVehicles.Count == wealth.VehicleCount
                && start.VehicleClass == wealth.VehicleClass && start.VehicleFuelPct == wealth.FuelPct && VerifyVehicleSpecs(start, wealth);
            Check(rep, vehSpecOk, $"VehicleCountAndSpecMatch: count={start.OwnedVehicles.Count}/{wealth.VehicleCount} class={start.VehicleClass}");
            Check(rep, VerifyVehicleClearances(start, index, out var vehErr), $"VehicleProximityAndClearance: {vehErr}");
            var spawnOk = start.SpawnY > start.SeaLevelY + 0.3f && start.SpawnMinBuildingClearanceM >= 1.8f && start.SpawnSlopeDeg <= 30f;
            Check(rep, spawnOk, $"SpawnGroundedSafe: y={start.SpawnY:F2} clear={start.SpawnMinBuildingClearanceM:F2}m slope={start.SpawnSlopeDeg:F1}deg");
            Check(rep, !wealth.OwnsHome || start.SpawnDistFromHomeM <= 18.0f, $"OwnedHomeProximity: spawnDist={start.SpawnDistFromHomeM:F2}m");
            Check(rep, VerifySaveReloadRoundtrip(start), "SaveReloadRoundtrip: GameStart fields diverged after JSON roundtrip");
            Check(rep, IsFiniteStart(start), "ZeroWarnings: NaN/Infinity or null field detected");
            rep.Passed = rep.AssertionsPassed == rep.AssertionsTotal;
            return rep;
        }

        private static bool VerifyDistinctFromOtherLocations(
            ResolvedGameStart[,,] grid, int sIdx, int wIdx, int lIdx, out float minDist)
        {
            minDist = float.MaxValue;
            var cur = grid[sIdx, wIdx, lIdx];
            for (var other = 0; other < 4; other++)
            {
                if (other == lIdx) continue;
                var o = grid[sIdx, wIdx, other];
                var dx = cur.SpawnX - o.SpawnX;
                var dz = cur.SpawnZ - o.SpawnZ;
                var d = MathF.Sqrt(dx * dx + dz * dz);
                if (d < minDist) minDist = d;
            }
            return minDist >= 80.0f;
        }

        private static bool VerifyVehicleSpecs(ResolvedGameStart start, GodotGameStartContract.WealthDef wealth)
        {
            for (var i = 0; i < start.OwnedVehicles.Count; i++)
            {
                var v = start.OwnedVehicles[i];
                if (v.FuelPct != wealth.FuelPct || string.IsNullOrWhiteSpace(v.VehicleClass)) return false;
            }
            return true;
        }

        private static bool VerifyVehicleClearances(ResolvedGameStart start, GameStartDistrictIndex index, out string err)
        {
            err = "";
            var vs = start.OwnedVehicles;
            for (var i = 0; i < vs.Count; i++)
            {
                var v = vs[i];
                if (v.DistFromHomeM > 28.0f) { err = $"veh[{i}] distFromHome={v.DistFromHomeM:F1}m > 28m"; return false; }
                if (v.MinBuildingClearanceM < 1.8f) { err = $"veh[{i}] clear={v.MinBuildingClearanceM:F2}m < 1.8m"; return false; }
                if (v.Y <= index.SeaLevelY + 0.3f) { err = $"veh[{i}] y={v.Y:F2} <= sea+0.3"; return false; }
                for (var j = i + 1; j < vs.Count; j++)
                {
                    var dx = v.X - vs[j].X; var dz = v.Z - vs[j].Z;
                    var sep = MathF.Sqrt(dx * dx + dz * dz);
                    if (sep < 5.0f) { err = $"veh[{i}]..[{j}] sep={sep:F2}m < 5.0m"; return false; }
                }
            }
            return true;
        }

        private static bool VerifySaveReloadRoundtrip(ResolvedGameStart start)
        {
            var doc = new GodotWorldSaveDocument { Slot = "lab_rt", Scenario = start.ScenarioTitle, GameStart = start };
            var json = JsonSerializer.Serialize(doc);
            var restored = JsonSerializer.Deserialize<GodotWorldSaveDocument>(json, ReadOpts)?.GameStart;
            return restored != null
                && restored.OwnedBuildingIndex == start.OwnedBuildingIndex
                && string.Equals(restored.TownName, start.TownName, StringComparison.Ordinal)
                && restored.StartingCash == start.StartingCash
                && restored.VehicleCount == start.VehicleCount
                && restored.SquadCount == start.SquadCount
                && restored.HasDogCompanion == start.HasDogCompanion
                && (restored.OwnedVehicles?.Count ?? 0) == start.OwnedVehicles.Count;
        }

        private static bool IsFiniteStart(ResolvedGameStart s)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.TownName) || string.IsNullOrWhiteSpace(s.DistrictZone)) return false;
            if (!float.IsFinite(s.SpawnX) || !float.IsFinite(s.SpawnY) || !float.IsFinite(s.SpawnZ) || !float.IsFinite(s.SpawnSlopeDeg)) return false;
            for (var i = 0; i < s.OwnedVehicles.Count; i++)
            {
                var v = s.OwnedVehicles[i];
                if (!float.IsFinite(v.X) || !float.IsFinite(v.Y) || !float.IsFinite(v.Z)) return false;
            }
            return true;
        }

        private static void PopulateLocationSummary(GameStartsLabReport rep, GameStartDistrictIndex index, ResolvedGameStart[,,] grid)
        {
            var minPair = float.MaxValue;
            var distinct = 0;
            for (var l = 0; l < 4; l++)
            {
                var sample = grid[0, 1, l];
                rep.Locations.Add(new GameStartLocationSummary
                {
                    LocationIndex = l,
                    LocationLabel = GodotGameStartContract.Locations[l].Label,
                    DistrictZone = GodotGameStartContract.Locations[l].DistrictZone,
                    TownName = sample.TownName,
                    AnchorX = MathF.Round(sample.SpawnX, 1),
                    AnchorZ = MathF.Round(sample.SpawnZ, 1),
                    Density80m = sample.NearbyBuildingDensity80m
                });
                var unique = true;
                for (var o = 0; o < l; o++)
                {
                    var prev = grid[0, 1, o];
                    var d = MathF.Sqrt((sample.SpawnX - prev.SpawnX) * (sample.SpawnX - prev.SpawnX) + (sample.SpawnZ - prev.SpawnZ) * (sample.SpawnZ - prev.SpawnZ));
                    if (d < minPair) minPair = d;
                    if (d < 80f) unique = false;
                }
                if (unique) distinct++;
            }
            rep.DistinctLocations = distinct;
            rep.MinPairwiseLocationDistM = minPair < float.MaxValue ? MathF.Round(minPair, 1) : 0f;
        }

        private static void Check(GameStartComboReport rep, bool cond, string failMsg)
        {
            if (cond) rep.AssertionsPassed++;
            else rep.Failures.Add(failMsg);
        }

        private static string BuildMarkdownReport(GameStartsLabReport r)
        {
            var sb = new StringBuilder(4096);
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine("# Zombera G23 Game Starts Verification Lab");
            sb.AppendLine();
            sb.AppendLine($"- **Verdict:** {(r.Ok ? "PASS" : "FAIL")} (`{r.CombosPassed}/{r.CombosTotal}` combos, `{r.AssertionsPassed}/{r.AssertionsTotal}` assertions)");
            sb.AppendLine($"- **Wealth Gate Catalog:** {(r.WealthGatePassed ? "PASS" : "FAIL")} (`{r.CatalogTownCount}` towns, `{r.CatalogPropertyCount}` appraised homes)");
            sb.AppendLine($"- **Seed:** `{r.SeedLabel}` (`{r.BuildingsInScene}` buildings) · **Elapsed:** `{r.ElapsedMs} ms` · **Min Pairwise Location Separation:** `{r.MinPairwiseLocationDistM.ToString("F1", inv)} m`");
            sb.AppendLine();
            sb.AppendLine("## Living Location Anchors (4 Distinct Districts)");
            sb.AppendLine("| # | Living Location | Zone | Town | Spawn XZ | Density (80m) |");
            sb.AppendLine("|---|---|---|---|---|---|");
            for (var i = 0; i < r.Locations.Count; i++)
            {
                var loc = r.Locations[i];
                sb.AppendLine($"| {loc.LocationIndex} | {loc.LocationLabel} | {loc.DistrictZone} | {loc.TownName} | `({loc.AnchorX.ToString("F1", inv)}, {loc.AnchorZ.ToString("F1", inv)})` | {loc.Density80m} |");
            }
            sb.AppendLine();
            sb.AppendLine("## 96-Combination Contract Matrix");
            sb.AppendLine("| Combo | Scenario | Wealth | Location | HomeIdx | Cars | Cash | Squad | Checks | Result |");
            sb.AppendLine("|---|---|---|---|---:|---:|---:|---:|---|---|");
            for (var i = 0; i < r.Combos.Count; i++)
            {
                var c = r.Combos[i]; var s = c.Start;
                var sq = s.HasDogCompanion ? $"{s.SquadCount}+K9" : s.SquadCount.ToString(inv);
                sb.AppendLine($"| `{c.ComboKey}` | {s.ScenarioTitle} | W{s.WealthTierIndex} | {s.DistrictZone} | {s.OwnedBuildingIndex} | {s.VehicleCount} ({s.VehicleClass}) | ${s.StartingCash} | {sq} | {c.AssertionsPassed}/{c.AssertionsTotal} | {(c.Passed ? "PASS" : "FAIL")} |");
            }
            return sb.ToString();
        }
    }
}
