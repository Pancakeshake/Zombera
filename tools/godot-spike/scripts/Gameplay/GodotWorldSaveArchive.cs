// GodotWorldSaveArchive.cs — Milestone G14 unified atomic full-world save/load archive
// (A:\ZomberaTemp\saves\<slot>.zombera.json via temp-write + File.Move) combining Tier-1
// PlaytestHost/tactical/appearance, G8 diggable terrain/bunkers/fortifications, G11 floodlights/
// barricades, and G12 16x16 outbreak heatmap with deterministic headless round-trip self-test.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed class GodotWorldSaveArchive
    {
        public const string SchemaVersion = "zombera-world-save/1";
        public const string DefaultSaveDirectory = @"A:\ZomberaTemp\saves";
        public const string FileExtension = ".zombera.json";

        private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true, IncludeFields = true };
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true, IncludeFields = true };

        private ZomberaMain _host;
        private string _saveDir = DefaultSaveDirectory;

        public string SaveDirectory => _saveDir;
        public bool IsInitialized => _host != null;
        internal WorldWindowSave CaptureWindowChanges() => _host?.EnterableBuildings?.CaptureWindowChanges();

        public void Initialize(ZomberaMain host, string saveDirectory = null)
        {
            _host = host;
            if (!string.IsNullOrWhiteSpace(saveDirectory)) _saveDir = saveDirectory;
        }

        internal void RestoreCalendarAndWindows(int day, float? hour, WorldWindowSave windows, ShopWindowRepairSave oldShop)
        {
            _host.RestoreWorldClock(day, hour);
            _host.EnterableBuildings.RestoreWindowChanges(windows, oldShop);
        }

        public WorldSaveOpResult SaveSlot(string slotName, string scenarioTitle = null)
        {
            if (_host == null) return Fail("host unavailable");
            var slot = SanitizeSlot(slotName);
            try
            {
                Directory.CreateDirectory(_saveDir);
                var doc = CaptureWorldDocument(slot, scenarioTitle);
                var json = JsonSerializer.Serialize(doc, WriteOpts);
                doc.Summary.Bytes = System.Text.Encoding.UTF8.GetByteCount(json);
                json = JsonSerializer.Serialize(doc, WriteOpts);

                var targetPath = GetSlotPath(slot);
                var tmpPath = targetPath + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, targetPath, overwrite: true);

                var info = new FileInfo(targetPath);
                doc.Summary.Bytes = info.Length;
                return new WorldSaveOpResult { Ok = true, Slot = slot, Path = targetPath, Bytes = info.Length, Summary = doc.Summary };
            }
            catch (Exception ex) { return Fail(ex.Message, slot); }
        }

        public WorldSaveOpResult LoadSlot(string slotName)
        {
            if (_host == null) return Fail("host unavailable");
            var slot = SanitizeSlot(slotName);
            var targetPath = GetSlotPath(slot);
            if (!File.Exists(targetPath)) return Fail($"save slot '{slot}' not found", slot);
            try
            {
                var raw = File.ReadAllText(targetPath);
                var doc = JsonSerializer.Deserialize<GodotWorldSaveDocument>(raw, ReadOpts);
                if (doc == null || !string.Equals(doc.Schema, SchemaVersion, StringComparison.Ordinal))
                    return Fail($"unsupported save schema '{doc?.Schema}'", slot);

                ApplyWorldDocument(doc);
                var bytes = new FileInfo(targetPath).Length;
                return new WorldSaveOpResult { Ok = true, Slot = slot, Path = targetPath, Bytes = bytes, Summary = doc.Summary };
            }
            catch (Exception ex) { return Fail(ex.Message, slot); }
        }

        public List<WorldSaveSlotInfo> ListSlots()
        {
            var result = new List<WorldSaveSlotInfo>(16);
            if (!Directory.Exists(_saveDir)) return result;
            var files = Directory.GetFiles(_saveDir, "*" + FileExtension, SearchOption.TopDirectoryOnly);
            Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(b).CompareTo(File.GetLastWriteTimeUtc(a)));

            for (var i = 0; i < files.Length; i++)
            {
                try
                {
                    var fi = new FileInfo(files[i]);
                    var doc = JsonSerializer.Deserialize<GodotWorldSaveDocument>(File.ReadAllText(files[i]), ReadOpts);
                    if (doc == null || !string.Equals(doc.Schema, SchemaVersion, StringComparison.Ordinal)) continue;
                    var slot = string.IsNullOrWhiteSpace(doc.Slot) ? StripExt(fi.Name) : doc.Slot;
                    var summary = doc.Summary ?? new WorldSaveSummaryDto();
                    summary.Bytes = fi.Length;
                    result.Add(new WorldSaveSlotInfo
                    {
                        Slot = slot, Path = files[i], SavedUtc = doc.SavedUtc ?? "", Seed = doc.Seed ?? "seed-1",
                        Scenario = string.IsNullOrWhiteSpace(doc.Scenario) ? "Lone Survivor" : doc.Scenario,
                        Day = Math.Max(1, doc.Day), Clock = string.IsNullOrWhiteSpace(doc.Clock) ? "08:30" : doc.Clock,
                        Weather = string.IsNullOrWhiteSpace(doc.Weather) ? "clear" : doc.Weather,
                        Bytes = fi.Length, Summary = summary
                    });
                }
                catch { /* skip corrupt archive file */ }
            }
            return result;
        }

        public bool DeleteSlot(string slotName)
        {
            var slot = SanitizeSlot(slotName);
            var targetPath = GetSlotPath(slot);
            if (!File.Exists(targetPath)) return false;
            try { File.Delete(targetPath); return true; } catch { return false; }
        }

        public WorldSaveSelfTestResult RunHeadlessSelfTest()
        {
            if (_host == null) return new WorldSaveSelfTestResult(false, "selftest_g14", 0, false, false, false, false);
            var slot = $"selftest_g14_{Guid.NewGuid():N}";

            // Seed distinct base + outbreak + terrain + fortification states to prove full archive round-trip.
            var sim = _host.SimHost;
            var cx = _host.CityCenter.X; var cz = _host.CityCenter.Y;
            sim?.ExecutePlaytestAction(new PlaytestActionRequest
            {
                Action = "build.place",
                Args = new Dictionary<string, JsonElement>
                {
                    ["pieceId"] = JsonSerializer.SerializeToElement("watchtower"),
                    ["tier"] = JsonSerializer.SerializeToElement(2),
                    ["x"] = JsonSerializer.SerializeToElement(cx + 6f),
                    ["y"] = JsonSerializer.SerializeToElement(0f),
                    ["z"] = JsonSerializer.SerializeToElement(cz + 6f),
                    ["free"] = JsonSerializer.SerializeToElement(true)
                }
            });
            _host.OutbreakHeatmap?.TriggerNoiseEvent(cx + 95f, cz - 75f, 108f, "G14 Save Probe", stepImmediately: true);

            var prePieces = sim?.GetPlaytestState()?.Base?.PlacedPieces?.Count ?? 0;
            var preChunks = _host.Landscaping.ModifiedChunkCount;
            var preBunkers = _host.Landscaping.Adapter.BunkerCount;
            var probeX = MathF.Floor(cx) + 12f; var probeZ = MathF.Floor(cz) + 8f;
            var preProbeY = _host.Landscaping.SampleModifiedHeight(probeX, probeZ);
            var preFloods = _host.Fortifications.FloodlightCount;
            var prePlanks = _host.Fortifications.LastBarricadePlanks;
            var prePowered = _host.Fortifications.IsPowered;
            var preOutbreak = _host.OutbreakHeatmap.GetHeatmapSnapshot();

            var originalClock = _host.LastFrame;
            _host.RestoreWorldClock(1001, 0f);
            var saveRes = SaveSlot(slot, "G14 SelfTest");
            _host.RestoreWorldClock(1, 10.5f);

            // Mutate / wipe all 4 live subsystems before loading the archive back.
            var livePieces = sim?.GetPlaytestState()?.Base?.PlacedPieces;
            if (livePieces != null)
                for (var i = 0; i < livePieces.Count; i++)
                    sim.ExecutePlaytestAction(new PlaytestActionRequest
                    {
                        Action = "build.remove",
                        Args = new Dictionary<string, JsonElement> { ["id"] = JsonSerializer.SerializeToElement(livePieces[i].Id) }
                    });
            _host.Landscaping.ApplyEdit("reset", cx, cz, 4f, 0f);
            _host.Fortifications.ClearAll();
            _host.Fortifications.ToggleGeneratorPower();
            _host.OutbreakHeatmap.ImportHeatGrid(new float[Crowd.GodotOutbreakHeatmapBridge.GridCells], 0, "");

            var loadRes = LoadSlot(slot);
            var clockOk = _host.LastFrame is { DayNumber: 1001, SimHours: 0f };
            _host.RestoreWorldClock(originalClock.DayNumber, originalClock.SimHours);

            var postPieces = sim?.GetPlaytestState()?.Base?.PlacedPieces?.Count ?? 0;
            var postProbeY = _host.Landscaping.SampleModifiedHeight(probeX, probeZ);
            var postOutbreak = _host.OutbreakHeatmap.GetHeatmapSnapshot();

            var terrainOk = loadRes.Ok && _host.Landscaping.ModifiedChunkCount >= Math.Max(1, preChunks)
                && _host.Landscaping.Adapter.BunkerCount == preBunkers && MathF.Abs(postProbeY - preProbeY) < 0.02f;
            var baseOk = loadRes.Ok && postPieces == prePieces && postPieces > 0;
            var fortOk = loadRes.Ok && _host.Fortifications.FloodlightCount == preFloods && preFloods >= 3
                && _host.Fortifications.LastBarricadePlanks == prePlanks && _host.Fortifications.IsPowered == prePowered;
            var outbreakOk = loadRes.Ok && postOutbreak.ActiveCells == preOutbreak.ActiveCells
                && MathF.Abs(postOutbreak.PeakHeat - preOutbreak.PeakHeat) < 0.01f && postOutbreak.PeakHeat > 0.1f;

            DeleteSlot(slot);
            var ok = saveRes.Ok && loadRes.Ok && saveRes.Bytes > 256 && terrainOk && baseOk && fortOk && outbreakOk && clockOk;
            return new WorldSaveSelfTestResult(ok, slot, saveRes.Bytes, terrainOk, baseOk, fortOk, outbreakOk)
                { ClockRestored = clockOk };
        }

        private GodotWorldSaveDocument CaptureWorldDocument(string slot, string scenarioTitle)
        {
            var ptCtrl = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var ptSnap = _host.SimHost?.GetPlaytestState();
            var tac = ptCtrl?.CrimsonUi?.CaptureTacticalState() ?? new GodotTacticalSaveState();
            var camXZ = _host.CameraController?.TargetXZ ?? _host.CityCenter;
            var survival = GodotPlaytestPersistence.CaptureRecord(ptSnap, tac, camXZ);
            survival.Appearance = GodotCharacterCreatorBridge.CaptureActiveProfile(_host.Subsystems?.ActorSystem, ptCtrl?.WorldConfig);

            var terrainJson = _host.Landscaping?.GetTerrainEditsJson() ?? "";
            var fortState = _host.Fortifications?.ExportState() ?? new SavedFortificationStateDto();
            var obSnap = _host.OutbreakHeatmap?.GetHeatmapSnapshot();
            var outbreakState = new SavedOutbreakStateDto
            {
                GridDim = Crowd.GodotOutbreakHeatmapBridge.GridDim,
                PeakHeat = obSnap?.PeakHeat ?? 0f,
                ActiveCells = obSnap?.ActiveCells ?? 0,
                SurgeCount = obSnap?.SurgeCount ?? 0,
                LastSurgeLabel = obSnap?.LastSurgeLabel ?? "",
                HeatCells = _host.OutbreakHeatmap?.ExportHeatGrid() ?? Array.Empty<float>()
            };

            var damagedBuildings = _host.DestructibleBuildings?.CaptureSaveStates() ?? new List<BuildingDestructionState>();
            var lootContainers = _host.WorldLoot?.CaptureSaveData() ?? new List<Zombera.Inventory.LootContainerSaveDataV1>();
            var perf = _host.GetPerfSnapshot();
            var summary = new WorldSaveSummaryDto
            {
                BasePieces = survival.PlacedPieces.Count,
                PowerNodes = survival.PowerNodes.Count,
                FarmPlots = survival.FarmPlots.Count,
                InventoryItems = survival.InventoryItems.Count,
                CarvedTerrainChunks = _host.Landscaping?.ModifiedChunkCount ?? 0,
                Bunkers = _host.Landscaping?.Adapter.BunkerCount ?? 0,
                FortifiedZones = _host.Landscaping?.Adapter.Fortifier.ZoneCount ?? 0,
                Floodlights = _host.Fortifications?.FloodlightCount ?? 0,
                Barricades = _host.Fortifications?.BarricadeCount ?? 0,
                OutbreakPeakHeat = outbreakState.PeakHeat,
                OutbreakActiveCells = outbreakState.ActiveCells,
                DamagedBuildings = damagedBuildings.Count,
                LootContainers = lootContainers.Count
            };

            return new GodotWorldSaveDocument
            {
                Schema = SchemaVersion, Slot = slot, SavedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"),
                Seed = string.IsNullOrWhiteSpace(perf.SeedLabel) ? survival.SeedId : perf.SeedLabel,
                Scenario = string.IsNullOrWhiteSpace(scenarioTitle) ? (ptCtrl?.WorldConfig?.ScenarioTitle ?? "Lone Survivor") : scenarioTitle,
                Day = Math.Max(1, perf.DayNumber), Clock = string.IsNullOrWhiteSpace(perf.ClockText) ? "10:30" : perf.ClockText,
                Weather = perf.Weather.ToString().ToLowerInvariant(), SimHours = perf.SimHours,
                Summary = summary, Playtest = survival, TerrainJson = terrainJson,
                Fortifications = fortState, Outbreak = outbreakState,
                GameStart = _host.GameStartApplier?.ActiveGameStart, DamagedBuildings = damagedBuildings,
                WindowChanges = CaptureWindowChanges(),
                LootContainers = lootContainers
            };
        }

        private void ApplyWorldDocument(GodotWorldSaveDocument doc)
        {
            var ptCtrl = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (doc.Playtest != null && _host.SimHost != null)
            {
                GodotPlaytestPersistence.RestoreFromRecord(
                    _host.SimHost, ptCtrl?.CrimsonUi, _host.CameraController,
                    doc.Playtest, _host.Subsystems?.ActorSystem, ptCtrl?.WorldConfig);
            }
            if (doc.GameStart != null)
                _host.GameStartApplier?.RestoreFromSave(doc.GameStart, _host, ptCtrl);
            if (!string.IsNullOrWhiteSpace(doc.TerrainJson))
                _host.Landscaping?.ApplyTerrainEditsJson(doc.TerrainJson);
            if (doc.Fortifications != null)
                _host.Fortifications?.RestoreState(doc.Fortifications);
            if (doc.Outbreak?.HeatCells != null && doc.Outbreak.HeatCells.Length > 0)
                _host.OutbreakHeatmap?.ImportHeatGrid(doc.Outbreak.HeatCells, doc.Outbreak.SurgeCount, doc.Outbreak.LastSurgeLabel);
            if (doc.DamagedBuildings != null)
                _host.DestructibleBuildings?.RestoreSaveStates(doc.DamagedBuildings);
            if (doc.LootContainers != null)
                _host.WorldLoot?.RestoreSaveData(doc.LootContainers);

            var weather = doc.Weather?.ToLowerInvariant() switch
            {
                "storm" or "rain" => WeatherPreset.Storm,
                "overcast" => WeatherPreset.Overcast,
                _ => WeatherPreset.Clear
            };
            _host.SetAtmosphereControl(null, weather, null);
            RestoreCalendarAndWindows(doc.Day, doc.SimHours, doc.WindowChanges, doc.ShopWindowRepair);
            ptCtrl?.SyncWorldRendererNow();
        }

        private string GetSlotPath(string safeSlot) => Path.Combine(_saveDir, safeSlot + FileExtension);

        private static WorldSaveOpResult Fail(string err, string slot = "") =>
            new() { Ok = false, Slot = slot, Error = err ?? "unknown error" };

        private static string StripExt(string fileName) =>
            fileName.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase)
                ? fileName.Substring(0, fileName.Length - FileExtension.Length) : Path.GetFileNameWithoutExtension(fileName);

        public static string SanitizeSlot(string raw)
        {
            var s = string.IsNullOrWhiteSpace(raw) ? $"quicksave_{DateTime.UtcNow:yyyyMMdd_HHmmss}" : raw.Trim();
            var chars = s.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_') chars[i] = '_';
            return new string(chars);
        }
    }
}
