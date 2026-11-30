// GodotPlaytestPersistence.cs — Complete Tier-1 PlaytestHost + Godot tactical save-slot serializer
// and live save -> mutate/reset -> reload -> verify round-trip harness for Milestone G6 parity.
// Writes real JSON slots under user://zombera_saves/ and restores built pieces, power nodes,
// crops, inventory & weapon equipment, squad health, and tactical formations via live Tier-1 APIs.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public static class GodotPlaytestPersistence
    {
        private const string SaveFolderVirtual = "user://zombera_saves/";
        private static readonly JsonSerializerOptions SaveJsonOpts = new() { WriteIndented = true };

        public static GodotSurvivalSaveRecord CaptureRecord(
            PlaytestStateSnapshot snap, GodotTacticalSaveState tactical, Vector2 cameraXZ)
        {
            var tac = CloneTactical(tactical);
            tac.CameraFocusX = cameraXZ.X;
            tac.CameraFocusZ = cameraXZ.Y;
            tac.HasCameraFocus = true;

            var rec = new GodotSurvivalSaveRecord
            {
                SeedId = string.IsNullOrWhiteSpace(snap?.SeedId) ? "seed-1" : snap.SeedId,
                SavedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'"),
                Tactical = tac,
                PowerProducedWatts = snap?.Base?.PowerProducedWatts ?? 0f,
                EquippedWeaponId = snap?.Combat?.EquippedWeaponId ?? "",
                EquippedIsMelee = snap?.Combat?.IsMelee ?? false,
                SquadHp = snap?.Health?.Hp ?? 100f,
                SquadMaxHp = snap?.Health?.MaxHp ?? 100f,
                HealthState = snap?.Health?.HealthState ?? "Healthy"
            };

            PopulateBaseEntries(rec, snap?.Base);
            PopulateInventoryEntries(rec, snap?.Inventory);
            return rec;
        }

        public static PlaytestActionResult ExecuteSaveAndReloadRoundTrip(
            GameSimWorldHost simHost,
            GodotCrimsonUiController crimsonUi,
            ZomberaCameraController camera,
            string slotName,
            IGodotActorSystem actors = null,
            GodotNewWorldConfig worldConfig = null)
        {
            if (simHost == null)
                return new PlaytestActionResult { Ok = false, Action = "save_and_reload", Summary = "SimHost unavailable" };

            var beforeState = simHost.GetPlaytestState();
            var beforeTactical = crimsonUi?.CaptureTacticalState() ?? new GodotTacticalSaveState();
            var camXZ = camera != null ? camera.TargetXZ : Vector2.Zero;
            var saved = CaptureRecord(beforeState, beforeTactical, camXZ);
            saved.Appearance = GodotCharacterCreatorBridge.CaptureActiveProfile(actors, worldConfig);

            var path = WriteSaveSlot(saved, slotName);
            MutateLiveStateForRoundTrip(simHost, crimsonUi, saved, actors, worldConfig);
            var mutatedState = simHost.GetPlaytestState();
            var mutatedTactical = crimsonUi?.CaptureTacticalState() ?? new GodotTacticalSaveState();

            var loaded = ReadSaveSlot(path);
            if (loaded == null)
                return new PlaytestActionResult { Ok = false, Action = "save_and_reload", Summary = $"Failed to deserialize save slot '{path}'" };

            RestoreFromRecord(simHost, crimsonUi, camera, loaded, actors, worldConfig);
            var restoredState = simHost.GetPlaytestState();
            var restoredTactical = crimsonUi?.CaptureTacticalState() ?? new GodotTacticalSaveState();
            var restoredAppearance = GodotCharacterCreatorBridge.CaptureActiveProfile(actors, worldConfig);

            return VerifyRestoration(saved, mutatedState, mutatedTactical, restoredState, restoredTactical, restoredAppearance, path);
        }

        private static string WriteSaveSlot(GodotSurvivalSaveRecord rec, string slotName)
        {
            var dir = ProjectSettings.GlobalizePath(SaveFolderVirtual);
            Directory.CreateDirectory(dir);
            var safe = string.IsNullOrWhiteSpace(slotName) ? "save_g6_roundtrip" : SanitizeToken(slotName);
            var fullPath = Path.Combine(dir, safe.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? safe : safe + ".json");
            File.WriteAllText(fullPath, JsonSerializer.Serialize(rec, SaveJsonOpts));
            return fullPath;
        }

        private static GodotSurvivalSaveRecord ReadSaveSlot(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath)) return null;
            return JsonSerializer.Deserialize<GodotSurvivalSaveRecord>(File.ReadAllText(fullPath));
        }

        private static void MutateLiveStateForRoundTrip(
            GameSimWorldHost simHost, GodotCrimsonUiController crimsonUi, GodotSurvivalSaveRecord saved,
            IGodotActorSystem actors, GodotNewWorldConfig worldConfig)
        {
            var live = simHost.GetPlaytestState();
            var pieces = live?.Base?.PlacedPieces;
            if (pieces != null)
                for (var i = 0; i < pieces.Count; i++)
                    Exec(simHost, "build.remove", ("id", pieces[i].Id));

            var nodes = live?.Base?.PowerNodes;
            if (nodes != null)
                for (var i = 0; i < nodes.Count; i++)
                    if (nodes[i].Online) { Exec(simHost, "power.toggle", ("nodeId", nodes[i].Id)); break; }

            Exec(simHost, "inventory.reset_loadout");
            Exec(simHost, "health.damage", ("damage", 24f), ("part", "Torso"), ("kind", "ZombieBite"));

            if (crimsonUi != null)
            {
                var mutatedTac = CloneTactical(saved.Tactical);
                mutatedTac.FormationPreset = (mutatedTac.FormationPreset + 2) % 5;
                mutatedTac.FormationSpacing = (mutatedTac.FormationSpacing + 1) % 3;
                mutatedTac.FormationDoctrine = (mutatedTac.FormationDoctrine + 1) % 3;
                if (mutatedTac.JobPriorities != null && mutatedTac.JobPriorities.Length > 0)
                    mutatedTac.JobPriorities[0] = (mutatedTac.JobPriorities[0] % 4) + 1;
                crimsonUi.ApplyTacticalState(mutatedTac);
            }

            if (actors != null && saved.Appearance != null)
            {
                var tempProfile = new CharacterAppearanceProfile
                {
                    Name = "TempMutated",
                    Gender = string.Equals(saved.Appearance.Gender, "Female", StringComparison.OrdinalIgnoreCase) ? "Male" : "Female",
                    OutfitPreset = "Biker Leather",
                    ClothingTintHex = "#524233"
                };
                GodotCharacterCreatorBridge.ApplyToLiveRig(tempProfile, actors, worldConfig, crimsonUi);
            }
        }

        private static void RestoreFromRecord(
            GameSimWorldHost simHost, GodotCrimsonUiController crimsonUi,
            ZomberaCameraController camera, GodotSurvivalSaveRecord rec,
            IGodotActorSystem actors, GodotNewWorldConfig worldConfig)
        {
            RestoreBuiltPieces(simHost, rec.PlacedPieces);
            RestorePowerNodes(simHost, rec.PowerNodes);
            RestoreFarmPlots(simHost, rec.FarmPlots);
            RestoreInventoryAndEquipment(simHost, rec);
            RestoreHealth(simHost, rec);

            if (rec.Appearance != null && (actors != null || worldConfig != null))
                GodotCharacterCreatorBridge.ApplyToLiveRig(rec.Appearance, actors, worldConfig, crimsonUi);
            if (crimsonUi != null && rec.Tactical != null)
                crimsonUi.ApplyTacticalState(rec.Tactical);
            if (camera != null && rec.Tactical is { HasCameraFocus: true })
                camera.JumpTo(new Vector2(rec.Tactical.CameraFocusX, rec.Tactical.CameraFocusZ), camera.Distance);
        }

        private static void RestoreBuiltPieces(GameSimWorldHost simHost, List<SavedPieceEntry> pieces)
        {
            var cur = simHost.GetPlaytestState()?.Base?.PlacedPieces;
            if (cur != null)
                for (var i = 0; i < cur.Count; i++)
                    Exec(simHost, "build.remove", ("id", cur[i].Id));

            if (pieces == null) return;
            for (var i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                Exec(simHost, "build.place",
                    ("pieceId", p.PieceId), ("tier", p.Tier),
                    ("x", p.X), ("y", p.Y), ("z", p.Z),
                    ("yawDeg", p.YawDeg), ("free", true));
            }
        }

        private static void RestorePowerNodes(GameSimWorldHost simHost, List<SavedPowerEntry> savedNodes)
        {
            if (savedNodes == null) return;
            var liveNodes = simHost.GetPlaytestState()?.Base?.PowerNodes;
            var byId = new Dictionary<string, PlaytestPowerNodeDto>(StringComparer.Ordinal);
            if (liveNodes != null)
                for (var i = 0; i < liveNodes.Count; i++)
                    if (!string.IsNullOrEmpty(liveNodes[i].Id)) byId[liveNodes[i].Id] = liveNodes[i];

            for (var i = 0; i < savedNodes.Count; i++)
            {
                var s = savedNodes[i];
                if (byId.TryGetValue(s.Id, out var cur))
                {
                    if (cur.Online != s.Online)
                        Exec(simHost, "power.toggle", ("nodeId", s.Id));
                }
                else
                {
                    Exec(simHost, "power.add", ("kind", s.Kind), ("x", s.X), ("z", s.Z));
                }
            }
        }

        private static void RestoreFarmPlots(GameSimWorldHost simHost, List<SavedCropEntry> savedPlots)
        {
            if (savedPlots == null) return;
            var livePlots = simHost.GetPlaytestState()?.Base?.FarmPlots;
            var byId = new Dictionary<long, PlaytestFarmPlotDto>();
            if (livePlots != null)
                for (var i = 0; i < livePlots.Count; i++) byId[livePlots[i].PlotId] = livePlots[i];

            for (var i = 0; i < savedPlots.Count; i++)
            {
                var s = savedPlots[i];
                if (string.Equals(s.Stage, "Empty", StringComparison.OrdinalIgnoreCase)) continue;
                var cur = byId.TryGetValue(s.PlotId, out var c) ? c : null;
                if (cur == null || string.Equals(cur.Stage, "Empty", StringComparison.OrdinalIgnoreCase))
                    Exec(simHost, "farm.plant", ("plotId", s.PlotId), ("cropId", s.CropId));
                if (s.Watered && (cur == null || !cur.Watered))
                    Exec(simHost, "farm.water", ("plotId", s.PlotId));
            }
        }

        private static void RestoreInventoryAndEquipment(GameSimWorldHost simHost, GodotSurvivalSaveRecord rec)
        {
            Exec(simHost, "inventory.reset_loadout");
            RestoreNearbyContainerCount(simHost, rec.NearbyLootCount);
            var wantQty = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var stolenMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (rec.InventoryItems != null)
            {
                for (var i = 0; i < rec.InventoryItems.Count; i++)
                {
                    var it = rec.InventoryItems[i];
                    if (string.IsNullOrWhiteSpace(it.ItemId)) continue;
                    wantQty[it.ItemId] = (wantQty.TryGetValue(it.ItemId, out var q) ? q : 0) + Math.Max(0, it.Quantity);
                    if (it.Stolen) stolenMap[it.ItemId] = true;
                }
            }

            var liveInv = simHost.GetPlaytestState()?.Inventory;
            var haveQty = CountItemsById(liveInv?.Items);
            foreach (var kv in wantQty)
            {
                var cur = haveQty.TryGetValue(kv.Key, out var h) ? h : 0;
                if (kv.Value > cur)
                    Exec(simHost, "inventory.give", ("itemId", kv.Key), ("qty", kv.Value - cur), ("stolen", stolenMap.ContainsKey(kv.Key)));
            }

            TrimExcessInventory(simHost, wantQty);
            RestoreEquippedSlots(simHost, rec);
        }

        private static void RestoreNearbyContainerCount(GameSimWorldHost simHost, int targetNearbyCount)
        {
            if (targetNearbyCount < 0) return;
            for (var guard = 0; guard < 16; guard++)
            {
                var nearby = simHost.GetPlaytestState()?.Inventory?.NearbyLoot;
                if (nearby == null || nearby.Count <= targetNearbyCount) break;
                var res = Exec(simHost, "inventory.loot", ("instanceId", nearby[0].InstanceId));
                if (!res.Ok) break;
            }
        }

        private static void TrimExcessInventory(GameSimWorldHost simHost, Dictionary<string, int> wantQty)
        {
            var items = simHost.GetPlaytestState()?.Inventory?.Items;
            if (items == null) return;
            var haveQty = CountItemsById(items);
            for (var i = 0; i < items.Count; i++)
            {
                var it = items[i];
                var target = wantQty.TryGetValue(it.ItemId, out var w) ? w : 0;
                var cur = haveQty.TryGetValue(it.ItemId, out var h) ? h : 0;
                if (cur <= target) continue;
                var drop = Math.Min(it.Quantity, cur - target);
                if (drop <= 0) continue;
                Exec(simHost, "inventory.drop", ("instanceId", it.InstanceId), ("qty", drop));
                haveQty[it.ItemId] = cur - drop;
            }
        }

        private static void RestoreEquippedSlots(GameSimWorldHost simHost, GodotSurvivalSaveRecord rec)
        {
            var curSlots = simHost.GetPlaytestState()?.Inventory?.EquippedSlots;
            if (curSlots != null)
                foreach (var kv in curSlots)
                    if (rec.EquippedSlots == null || !rec.EquippedSlots.ContainsKey(kv.Key))
                        Exec(simHost, "inventory.unequip", ("slot", kv.Key));

            if (rec.EquippedSlots != null)
                foreach (var kv in rec.EquippedSlots)
                    if (!string.IsNullOrWhiteSpace(kv.Value))
                        Exec(simHost, "inventory.equip", ("itemId", kv.Value));

            if (rec.EquippedIsMelee)
            {
                Exec(simHost, "inventory.unequip", ("slot", "Primary"));
                Exec(simHost, "inventory.unequip", ("slot", "Secondary"));
                Exec(simHost, "inventory.unequip", ("slot", "Holster"));
                if (!string.IsNullOrWhiteSpace(rec.EquippedWeaponId))
                    Exec(simHost, "inventory.equip", ("itemId", rec.EquippedWeaponId));
            }
        }

        private static void RestoreHealth(GameSimWorldHost simHost, GodotSurvivalSaveRecord rec)
        {
            Exec(simHost, "health.heal", ("kind", "full_heal"), ("part", "Torso"));
            var deficit = rec.SquadMaxHp - rec.SquadHp;
            if (deficit > 1.0f)
                Exec(simHost, "health.damage", ("damage", deficit), ("part", "Torso"), ("kind", "Blunt"));
        }

        private static PlaytestActionResult VerifyRestoration(
            GodotSurvivalSaveRecord saved,
            PlaytestStateSnapshot mutated, GodotTacticalSaveState mutatedTac,
            PlaytestStateSnapshot restored, GodotTacticalSaveState restoredTac,
            CharacterAppearanceProfile restoredAppearance, string savePath)
        {
            var piecesOk = (restored?.Base?.PlacedPieces?.Count ?? 0) == saved.PlacedPieces.Count;
            var powerOk = (restored?.Base?.PowerNodes?.Count ?? 0) == saved.PowerNodes.Count
                && MathF.Abs((restored?.Base?.PowerProducedWatts ?? 0f) - saved.PowerProducedWatts) <= 1f;
            var cropsOk = CountPlanted(restored?.Base?.FarmPlots) == CountSavedPlanted(saved.FarmPlots);
            var invOk = TotalItemCount(restored?.Inventory?.Items) == TotalSavedItemCount(saved.InventoryItems)
                && string.Equals(restored?.Combat?.EquippedWeaponId ?? "", saved.EquippedWeaponId, StringComparison.OrdinalIgnoreCase);
            var healthOk = MathF.Abs((restored?.Health?.Hp ?? 0f) - saved.SquadHp) <= 1.5f;
            var formOk = restoredTac.FormationPreset == saved.Tactical.FormationPreset
                && restoredTac.FormationSpacing == saved.Tactical.FormationSpacing
                && restoredTac.FormationDoctrine == saved.Tactical.FormationDoctrine;
            var appearanceOk = saved.Appearance == null || (restoredAppearance != null
                && string.Equals(restoredAppearance.Name, saved.Appearance.Name, StringComparison.Ordinal)
                && string.Equals(restoredAppearance.Gender, saved.Appearance.Gender, StringComparison.OrdinalIgnoreCase)
                && string.Equals(restoredAppearance.OutfitPreset, saved.Appearance.OutfitPreset, StringComparison.OrdinalIgnoreCase)
                && string.Equals(restoredAppearance.ClothingTintHex, saved.Appearance.ClothingTintHex, StringComparison.OrdinalIgnoreCase));
            var mutatedDiverged = (mutated?.Base?.PlacedPieces?.Count ?? -1) != saved.PlacedPieces.Count
                || MathF.Abs((mutated?.Health?.Hp ?? 100f) - saved.SquadHp) > 0.5f
                || mutatedTac.FormationPreset != saved.Tactical.FormationPreset;

            var allOk = piecesOk && powerOk && cropsOk && invOk && healthOk && formOk && appearanceOk && mutatedDiverged;
            var summary = allOk
                ? $"Save/Reload verified 7/7 ({saved.PlacedPieces.Count} pieces, {saved.PowerNodes.Count} power, {CountSavedPlanted(saved.FarmPlots)} crops, {TotalSavedItemCount(saved.InventoryItems)} items, HP {restored.Health.Hp:F0}, Form {restoredTac.FormationPreset}, Rig {restoredAppearance?.Name})"
                : $"Save/Reload mismatch: pieces={piecesOk} power={powerOk} crops={cropsOk} inv={invOk} health={healthOk} form={formOk} appearance={appearanceOk} diverged={mutatedDiverged}";

            return new PlaytestActionResult
            {
                Ok = allOk, Action = "save_and_reload", Summary = summary,
                Detail = new
                {
                    saveFile = Path.GetFileName(savePath), mutatedDiverged,
                    piecesRestored = piecesOk, powerRestored = powerOk, cropsRestored = cropsOk,
                    inventoryRestored = invOk, healthRestored = healthOk, formationsRestored = formOk,
                    appearanceRestored = appearanceOk,
                    pieceCount = restored?.Base?.PlacedPieces?.Count ?? 0,
                    powerNodes = restored?.Base?.PowerNodes?.Count ?? 0,
                    plantedCrops = CountPlanted(restored?.Base?.FarmPlots),
                    totalItems = TotalItemCount(restored?.Inventory?.Items),
                    equippedWeapon = restored?.Combat?.EquippedWeaponId ?? "",
                    squadHp = restored?.Health?.Hp ?? 0f,
                    formationPreset = restoredTac.FormationPreset,
                    appearanceName = restoredAppearance?.Name ?? "",
                    appearanceGender = restoredAppearance?.Gender ?? ""
                },
                State = restored
            };
        }

        private static void PopulateBaseEntries(GodotSurvivalSaveRecord rec, PlaytestBaseSnapshot b)
        {
            if (b == null) return;
            if (b.PlacedPieces != null)
                for (var i = 0; i < b.PlacedPieces.Count; i++)
                {
                    var p = b.PlacedPieces[i];
                    rec.PlacedPieces.Add(new SavedPieceEntry { PieceId = p.PieceId, Tier = p.Tier, X = p.X, Y = p.Y, Z = p.Z, YawDeg = p.YawDeg });
                }
            if (b.PowerNodes != null)
                for (var i = 0; i < b.PowerNodes.Count; i++)
                {
                    var n = b.PowerNodes[i];
                    rec.PowerNodes.Add(new SavedPowerEntry { Id = n.Id, Kind = n.Kind, X = n.X, Z = n.Z, Online = n.Online });
                }
            if (b.FarmPlots != null)
                for (var i = 0; i < b.FarmPlots.Count; i++)
                {
                    var f = b.FarmPlots[i];
                    rec.FarmPlots.Add(new SavedCropEntry { PlotId = f.PlotId, CropId = f.CropId, Stage = f.Stage, Watered = f.Watered });
                }
            if (b.Fires != null)
                for (var i = 0; i < b.Fires.Count; i++)
                    if (b.Fires[i].Lit) rec.ActiveLitFires++;
        }

        private static void PopulateInventoryEntries(GodotSurvivalSaveRecord rec, PlaytestInventorySnapshot inv)
        {
            if (inv == null) return;
            rec.NearbyLootCount = inv.NearbyLoot?.Count ?? 0;
            if (inv.Items != null)
                for (var i = 0; i < inv.Items.Count; i++)
                {
                    var it = inv.Items[i];
                    rec.InventoryItems.Add(new SavedItemEntry { ItemId = it.ItemId, Quantity = it.Quantity, Stolen = it.Stolen });
                }
            if (inv.EquippedSlots != null)
                foreach (var kv in inv.EquippedSlots)
                    rec.EquippedSlots[kv.Key] = kv.Value;
        }

        private static Dictionary<string, int> CountItemsById(List<PlaytestInventoryItemDto> items)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (items == null) return map;
            for (var i = 0; i < items.Count; i++)
                map[items[i].ItemId] = (map.TryGetValue(items[i].ItemId, out var c) ? c : 0) + items[i].Quantity;
            return map;
        }

        private static int CountPlanted(List<PlaytestFarmPlotDto> plots)
        {
            var c = 0;
            if (plots != null)
                for (var i = 0; i < plots.Count; i++)
                    if (!string.Equals(plots[i].Stage, "Empty", StringComparison.OrdinalIgnoreCase)) c++;
            return c;
        }

        private static int CountSavedPlanted(List<SavedCropEntry> plots)
        {
            var c = 0;
            if (plots != null)
                for (var i = 0; i < plots.Count; i++)
                    if (!string.Equals(plots[i].Stage, "Empty", StringComparison.OrdinalIgnoreCase)) c++;
            return c;
        }

        private static int TotalItemCount(List<PlaytestInventoryItemDto> items)
        {
            var sum = 0;
            if (items != null) for (var i = 0; i < items.Count; i++) sum += items[i].Quantity;
            return sum;
        }

        private static int TotalSavedItemCount(List<SavedItemEntry> items)
        {
            var sum = 0;
            if (items != null) for (var i = 0; i < items.Count; i++) sum += items[i].Quantity;
            return sum;
        }

        private static GodotTacticalSaveState CloneTactical(GodotTacticalSaveState src)
        {
            src ??= new GodotTacticalSaveState();
            return new GodotTacticalSaveState
            {
                FormationPreset = src.FormationPreset,
                FormationSpacing = src.FormationSpacing,
                FormationFacing = src.FormationFacing,
                FormationDoctrine = src.FormationDoctrine,
                JobPriorities = src.JobPriorities != null ? (int[])src.JobPriorities.Clone() : null,
                ShiftSchedule = src.ShiftSchedule != null ? (int[])src.ShiftSchedule.Clone() : null,
                CameraFocusX = src.CameraFocusX,
                CameraFocusZ = src.CameraFocusZ,
                HasCameraFocus = src.HasCameraFocus
            };
        }

        private static PlaytestActionResult Exec(GameSimWorldHost simHost, string action, params (string Key, object Val)[] pairs)
        {
            var dict = new Dictionary<string, JsonElement>(pairs.Length);
            for (var i = 0; i < pairs.Length; i++)
                dict[pairs[i].Key] = JsonSerializer.SerializeToElement(pairs[i].Val);
            return simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = action, Args = dict });
        }

        private static string SanitizeToken(string raw)
        {
            var chars = new char[raw.Length];
            for (var i = 0; i < raw.Length; i++)
                chars[i] = char.IsLetterOrDigit(raw[i]) || raw[i] == '_' || raw[i] == '-' ? raw[i] : '_';
            return new string(chars);
        }
    }
}
