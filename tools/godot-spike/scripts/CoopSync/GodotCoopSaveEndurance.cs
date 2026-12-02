// GodotCoopSaveEndurance.cs — L19 atomic save write (.tmp -> move), schema version validator,
// corrupt-slot backup/fallback recovery guard, and 7-domain world state fidelity round-trip verifier.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Zombera.GodotSpike.CoopSync
{
    public static class GodotCoopSaveEndurance
    {
        public const string CompanionSchemaVersion = "zombera-world-endurance/1";
        public const string CompanionExtension = ".zombera.coopstate.json";
        private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
        private static readonly JsonSerializerOptions WriteOpts = new() { WriteIndented = true, IncludeFields = true };
        private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true, IncludeFields = true };

        public static string GetPrimaryPath(string saveDir, string safeSlot) =>
            Path.Combine(saveDir, safeSlot + GodotWorldSaveArchive.FileExtension);

        public static string GetCompanionPath(string saveDir, string safeSlot) =>
            Path.Combine(saveDir, safeSlot + CompanionExtension);

        public static string GetBackupPath(string path) => path + ".bak";

        // Atomic write via WriteThrough temp file + overwrite rename (zero partial files on crash).
        public static long WriteAtomicUtf8(string targetPath, string jsonContent)
        {
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            var tmpPath = targetPath + ".tmp";
            var bytes = Utf8NoBom.GetBytes(jsonContent ?? "{}");
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmpPath, targetPath, overwrite: true);
            return bytes.Length;
        }

        public static bool BackupValidSlotIfExists(string saveDir, string safeSlot)
        {
            var primary = GetPrimaryPath(saveDir, safeSlot);
            var validation = ValidateArchiveSlot(saveDir, safeSlot);
            if (!validation.PrimaryExists || !validation.SchemaValid) return false;

            var ok = CopyAtomic(primary, GetBackupPath(primary));
            var comp = GetCompanionPath(saveDir, safeSlot);
            if (validation.CompanionExists && validation.CompanionValid)
                CopyAtomic(comp, GetBackupPath(comp));
            return ok;
        }

        public static SaveSlotValidationResult ValidateArchiveSlot(string saveDir, string safeSlot)
        {
            var primary = GetPrimaryPath(saveDir, safeSlot);
            var comp = GetCompanionPath(saveDir, safeSlot);
            var hasTmp = File.Exists(primary + ".tmp") || File.Exists(comp + ".tmp");
            var hasBak = ValidatePrimaryFile(GetBackupPath(primary), out _, out _);

            if (!File.Exists(primary))
                return new SaveSlotValidationResult { Ok = false, Slot = safeSlot, HasValidBackup = hasBak, HasLeftoverTmp = hasTmp, ErrorCode = "not_found", Error = $"save slot '{safeSlot}' not found" };

            var primaryOk = ValidatePrimaryFile(primary, out var schemaFound, out var primaryErr);
            var compExists = File.Exists(comp);
            var compOk = !compExists || ValidateCompanionFile(comp, out _);
            var (errCode, errMsg) = ResolveValidationError(primaryOk, schemaFound, primaryErr, compOk, hasTmp);
            var ok = primaryOk && compOk && !hasTmp;
            return new SaveSlotValidationResult
            {
                Ok = ok, Slot = safeSlot, PrimaryExists = true, SchemaValid = primaryOk, SchemaFound = schemaFound,
                CompanionExists = compExists, CompanionValid = compOk, HasValidBackup = hasBak, HasLeftoverTmp = hasTmp,
                ErrorCode = errCode, Error = errMsg
            };
        }

        private static (string Code, string Message) ResolveValidationError(bool primaryOk, string schemaFound, string primaryErr, bool compOk, bool hasTmp)
        {
            if (!primaryOk)
                return (string.IsNullOrEmpty(schemaFound) ? "corrupt_slot" : "schema_mismatch", primaryErr);
            if (!compOk)
                return ("corrupt_companion", "companion checksum or schema invalid");
            if (hasTmp)
                return ("leftover_tmp", "leftover .tmp file detected");
            return ("", "");
        }

        // Corrupt-slot fallback guard: atomically restores valid .bak backup when primary slot is corrupt or wrong schema.
        public static bool TryRecoverCorruptSlot(string saveDir, string safeSlot, out string recoveryReason)
        {
            recoveryReason = "";
            var primary = GetPrimaryPath(saveDir, safeSlot);
            var bak = GetBackupPath(primary);
            if (!ValidatePrimaryFile(bak, out _, out _)) return false;

            if (!CopyAtomic(bak, primary)) return false;
            var comp = GetCompanionPath(saveDir, safeSlot);
            var compBak = GetBackupPath(comp);
            if (File.Exists(compBak) && ValidateCompanionFile(compBak, out _))
                CopyAtomic(compBak, comp);
            recoveryReason = "restored_from_atomic_backup";
            return true;
        }

        public static void DeleteCompanionAndBackups(string saveDir, string safeSlot)
        {
            var primary = GetPrimaryPath(saveDir, safeSlot);
            var comp = GetCompanionPath(saveDir, safeSlot);
            TryDeleteFile(primary + ".tmp");
            TryDeleteFile(GetBackupPath(primary));
            TryDeleteFile(comp);
            TryDeleteFile(comp + ".tmp");
            TryDeleteFile(GetBackupPath(comp));
        }

        public static long CaptureAndWriteCompanion(ZomberaMain host, string saveDir, string safeSlot)
        {
            if (host == null) return 0;
            var env = CaptureEnvelope(host, safeSlot);
            env.PayloadHash = ComputePayloadHash(env);
            var json = JsonSerializer.Serialize(env, WriteOpts);
            return WriteAtomicUtf8(GetCompanionPath(saveDir, safeSlot), json);
        }

        public static bool TryRestoreCompanion(ZomberaMain host, string saveDir, string safeSlot)
        {
            if (host == null) return false;
            var compPath = GetCompanionPath(saveDir, safeSlot);
            if (!File.Exists(compPath) || !ValidateCompanionFile(compPath, out var env) || env == null) return false;

            var sync = host.CoopWorldSync;
            if (sync != null)
            {
                for (var i = 0; i < env.Vehicles.Count; i++)
                {
                    var v = env.Vehicles[i];
                    sync.RecordVehicle(new VehicleStateDelta
                    {
                        VehicleId = v.VehicleId, PosX = v.PosX, PosZ = v.PosZ, Yaw = v.Yaw, Speed = v.Speed,
                        Fuel = v.Fuel, DriverPeerId = v.DriverPeerId, HeadlightsOn = v.HeadlightsOn,
                        SirenOn = v.SirenOn, OccupantMask = v.OccupantMask, HpPct = v.HpPct
                    });
                }
                for (var i = 0; i < env.Fortifications.Count; i++)
                {
                    var f = env.Fortifications[i];
                    sync.RecordFortification(new FortificationHpDelta
                    {
                        FortificationId = f.FortificationId, Qx = f.Qx, Qz = f.Qz, Hp = f.Hp,
                        MaxHp = f.MaxHp, Kind = f.Kind, Flags = f.Flags
                    });
                }
            }
            return true;
        }

        // Deterministic zero-GPU atomic save/load round-trip proof verifying all 4 guards + all 7 state fidelity domains.
        public static SaveEnduranceRoundTripResult RunAtomicSaveRoundTripTest(GodotWorldSaveArchive liveArchive = null)
        {
            var tempDir = Path.Combine(GodotWorldSaveArchive.DefaultSaveDirectory, $"_l19_endurance_{Guid.NewGuid():N}");
            const string slot = "endurance_slot";
            const string badSchemaSlot = "endurance_bad_schema";
            try
            {
                Directory.CreateDirectory(tempDir);
                var expected = BuildDeterministicReferenceEnvelope(slot);
                expected.PayloadHash = ComputePayloadHash(expected);
                var primaryDoc = BuildDeterministicPrimaryDocument(slot, expected);

                var primaryPath = GetPrimaryPath(tempDir, slot);
                var compPath = GetCompanionPath(tempDir, slot);
                var bytesPrimary = WriteAtomicUtf8(primaryPath, JsonSerializer.Serialize(primaryDoc, WriteOpts));
                var bytesComp = WriteAtomicUtf8(compPath, JsonSerializer.Serialize(expected, WriteOpts));
                var atomicOk = bytesPrimary > 256 && bytesComp > 256 && !File.Exists(primaryPath + ".tmp") && !File.Exists(compPath + ".tmp");

                // Backup valid slot before overwrite, then test schema mismatch rejection
                var bakCreated = BackupValidSlotIfExists(tempDir, slot);
                var badDoc = BuildDeterministicPrimaryDocument(badSchemaSlot, expected);
                badDoc.Schema = "zombera-world-save/999";
                WriteAtomicUtf8(GetPrimaryPath(tempDir, badSchemaSlot), JsonSerializer.Serialize(badDoc, WriteOpts));
                var badVal = ValidateArchiveSlot(tempDir, badSchemaSlot);
                var goodVal = ValidateArchiveSlot(tempDir, slot);
                var schemaOk = goodVal.Ok && !badVal.Ok && badVal.ErrorCode == "schema_mismatch";

                // Corrupt primary + companion files with truncated JSON, verify corrupt detection + .bak recovery
                File.WriteAllText(primaryPath, "{ \"schema\": \"zombera-world-save/1\", \"corrupt_truncated", Utf8NoBom);
                File.WriteAllText(compPath, "{ \"schema\": \"zombera-world-endurance/1\", \"bad", Utf8NoBom);
                var corruptVal = ValidateArchiveSlot(tempDir, slot);
                var recovered = TryRecoverCorruptSlot(tempDir, slot, out var reason);
                var postRecoverVal = ValidateArchiveSlot(tempDir, slot);
                var corruptFallbackOk = bakCreated && !corruptVal.Ok && recovered && reason == "restored_from_atomic_backup" && postRecoverVal.Ok;

                // Reload recovered files & assert exact 7-domain fidelity
                var reloadedPrimary = JsonSerializer.Deserialize<GodotWorldSaveDocument>(File.ReadAllText(primaryPath, Utf8NoBom), ReadOpts);
                ValidateCompanionFile(compPath, out var reloadedEnv);
                var liveOk = VerifyLiveArchiveIfAvailable(liveArchive);
                return VerifyAllSevenDomains(expected, reloadedPrimary, reloadedEnv, atomicOk && liveOk, schemaOk, corruptFallbackOk, bytesPrimary + bytesComp);
            }
            catch (Exception ex)
            {
                return new SaveEnduranceRoundTripResult { Ok = false, Error = ex.Message };
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { /* ignore cleanup error */ }
            }
        }

        private static bool VerifyLiveArchiveIfAvailable(GodotWorldSaveArchive archive)
        {
            if (archive == null || !archive.IsInitialized) return true;
            const string liveSlot = "l19_live_atomic_probe";
            try
            {
                var saveRes = archive.SaveSlot(liveSlot, "L19 Atomic Probe");
                if (!saveRes.Ok) return false;
                var val = ValidateArchiveSlot(archive.SaveDirectory, saveRes.Slot);
                return val.Ok && !val.HasLeftoverTmp;
            }
            finally
            {
                archive.DeleteSlot(liveSlot);
                DeleteCompanionAndBackups(archive.SaveDirectory, liveSlot);
            }
        }

        private static CoopWorldEnduranceEnvelope CaptureEnvelope(ZomberaMain host, string safeSlot)
        {
            var ptCtrl = host.Subsystems?.GameplaySystem as GodotPlaytestController;
            var ptSnap = host.SimHost?.GetPlaytestState();
            var perf = host.GetPerfSnapshot();
            var env = new CoopWorldEnduranceEnvelope
            {
                Slot = safeSlot,
                SavedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture),
                Appearance = GodotCharacterCreatorBridge.CaptureActiveProfile(host.Subsystems?.ActorSystem, ptCtrl?.WorldConfig) ?? new CharacterAppearanceProfile(),
                EquippedWeaponId = ptSnap?.Combat?.EquippedWeaponId ?? "",
                Cash = ptSnap?.Inventory?.Cash ?? 0,
                PerimeterPowered = host.Fortifications?.IsPowered ?? true,
                PlacedPiecesCount = ptSnap?.Base?.PlacedPieces?.Count ?? 0,
                WantedStars = ptSnap?.WorldMeta?.WantedStars ?? 0,
                WantedHeat = ptSnap?.WorldMeta?.WantedHeat ?? 0,
                Day = Math.Max(1, perf.DayNumber),
                Clock = string.IsNullOrWhiteSpace(perf.ClockText) ? "08:30" : perf.ClockText,
                SimHours = perf.SimHours,
                Weather = perf.Weather.ToString().ToLowerInvariant()
            };
            CopyInventoryAndFactions(ptSnap, env);
            CopyOutbreakAndSyncState(host, env);
            return env;
        }

        private static void CopyInventoryAndFactions(ZomberaOrchHub.WorldSim.Playtest.PlaytestStateSnapshot ptSnap, CoopWorldEnduranceEnvelope env)
        {
            if (ptSnap?.Inventory?.Items != null)
                for (var i = 0; i < ptSnap.Inventory.Items.Count; i++)
                {
                    var it = ptSnap.Inventory.Items[i];
                    env.InventoryItems.Add(new SavedItemEntry { ItemId = it.ItemId ?? "", Quantity = it.Quantity, Stolen = it.Stolen });
                }
            if (ptSnap?.Inventory?.EquippedSlots != null)
                foreach (var kv in ptSnap.Inventory.EquippedSlots) env.EquippedSlots[kv.Key] = kv.Value ?? "";
            if (ptSnap?.WorldMeta?.FactionStandings != null)
                foreach (var kv in ptSnap.WorldMeta.FactionStandings) env.FactionStandings[kv.Key] = kv.Value;
        }

        private static void CopyOutbreakAndSyncState(ZomberaMain host, CoopWorldEnduranceEnvelope env)
        {
            var ob = host.OutbreakHeatmap?.GetHeatmapSnapshot();
            env.Outbreak = new SavedOutbreakStateDto
            {
                GridDim = Crowd.GodotOutbreakHeatmapBridge.GridDim,
                PeakHeat = ob?.PeakHeat ?? 0f,
                ActiveCells = ob?.ActiveCells ?? 0,
                SurgeCount = ob?.SurgeCount ?? 0,
                LastSurgeLabel = ob?.LastSurgeLabel ?? "",
                HeatCells = host.OutbreakHeatmap?.ExportHeatGrid() ?? Array.Empty<float>()
            };
            var sync = host.CoopWorldSync;
            if (sync != null)
            {
                foreach (var v in sync.Vehicles.Values)
                    env.Vehicles.Add(new SavedVehicleEntry
                    {
                        VehicleId = v.VehicleId, PosX = v.PosX, PosZ = v.PosZ, Yaw = v.Yaw, Speed = v.Speed,
                        Fuel = v.Fuel, DriverPeerId = v.DriverPeerId, OccupantMask = v.OccupantMask,
                        HpPct = v.HpPct, HeadlightsOn = v.HeadlightsOn, SirenOn = v.SirenOn
                    });
                foreach (var f in sync.Fortifications.Values)
                    env.Fortifications.Add(new SavedFortificationHpEntry
                    {
                        FortificationId = f.FortificationId, Qx = f.Qx, Qz = f.Qz, Hp = f.Hp,
                        MaxHp = f.MaxHp, Kind = f.Kind, Flags = f.Flags
                    });
            }
            else if (host.LastFrame?.Cars != null)
            {
                var maxCars = Math.Min(host.LastFrame.Cars.Count, 16);
                for (var i = 0; i < maxCars; i++)
                {
                    var c = host.LastFrame.Cars[i];
                    env.Vehicles.Add(new SavedVehicleEntry { VehicleId = c.Id, PosX = c.X, PosZ = c.Z, Yaw = c.Yaw, Speed = c.Speed, Fuel = 100f, HpPct = 100 });
                }
            }
        }

        private static CoopWorldEnduranceEnvelope BuildDeterministicReferenceEnvelope(string slot)
        {
            var cells = new float[256];
            cells[18] = 0.84f; cells[67] = 0.62f; cells[142] = 0.91f;
            return new CoopWorldEnduranceEnvelope
            {
                Slot = slot, SavedUtc = "2026-12-02 11:00:00 UTC",
                Appearance = new CharacterAppearanceProfile
                {
                    Name = "Elena Vance", Gender = "Female", OutfitPreset = "Tactical Vest",
                    JacketIdx = 1, PantsIdx = 2, SkinTintIdx = 2, HairTintIdx = 3,
                    SkinTintHex = "#c6926c", HairTintHex = "#853824", ClothingTintHex = "#333842",
                    BodyDna = new[] { 0.48f, 0.55f, 0.51f, 0.49f, 0.52f, 0.50f, 0.46f, 0.53f, 0.58f }
                },
                InventoryItems = new List<SavedItemEntry>
                {
                    new() { ItemId = "medkit_field", Quantity = 3, Stolen = false },
                    new() { ItemId = "ammo_9mm", Quantity = 45, Stolen = true }
                },
                EquippedSlots = new Dictionary<string, string> { ["Primary"] = "carbine_m4", ["Pack"] = "field_pack" },
                EquippedWeaponId = "carbine_m4", Cash = 640,
                Vehicles = new List<SavedVehicleEntry>
                {
                    new() { VehicleId = 42, PosX = 48.5f, PosZ = -22.25f, Yaw = 1.25f, Speed = 14.5f, Fuel = 78.5f, DriverPeerId = 2, OccupantMask = 3, HpPct = 92, HeadlightsOn = true }
                },
                Fortifications = new List<SavedFortificationHpEntry>
                {
                    new() { FortificationId = 701, Qx = WorldSyncCodec.QuantPos(16f), Qz = WorldSyncCodec.QuantPos(-8f), Hp = 65, MaxHp = 100, Kind = 1, Flags = 2 }
                },
                PerimeterPowered = true, PlacedPiecesCount = 4,
                Outbreak = new SavedOutbreakStateDto { GridDim = 16, ActiveCells = 3, PeakHeat = 0.91f, SurgeCount = 2, LastSurgeLabel = "Downtown Sirens", HeatCells = cells },
                FactionStandings = new Dictionary<string, int> { ["Ironhaven"] = 45, ["Government"] = -20, ["Bandits"] = -80, ["Survivors"] = 60 },
                WantedStars = 2, WantedHeat = 38,
                Day = 4, Clock = "17:15", SimHours = 17.25f, Weather = "storm"
            };
        }

        private static GodotWorldSaveDocument BuildDeterministicPrimaryDocument(string slot, CoopWorldEnduranceEnvelope e) => new()
        {
            Schema = GodotWorldSaveArchive.SchemaVersion, Slot = slot, SavedUtc = e.SavedUtc,
            Seed = "wb-par-seed-1", Scenario = "Endurance Probe",
            Day = e.Day, Clock = e.Clock, Weather = e.Weather, SimHours = e.SimHours,
            Playtest = new GodotSurvivalSaveRecord
            {
                SeedId = "wb-par-seed-1", SavedUtc = e.SavedUtc, Appearance = e.Appearance,
                InventoryItems = e.InventoryItems, EquippedSlots = e.EquippedSlots, EquippedWeaponId = e.EquippedWeaponId
            },
            Fortifications = new SavedFortificationStateDto
            {
                HasDeployedPerimeter = true, IsPowered = e.PerimeterPowered, StakeDurability = 82f,
                Barricades = new List<SavedBarricadeDto> { new() { X = 16f, Z = -8f, YawDeg = 90f, Hp = 65f } }
            },
            Outbreak = e.Outbreak
        };

        private static SaveEnduranceRoundTripResult VerifyAllSevenDomains(
            CoopWorldEnduranceEnvelope exp, GodotWorldSaveDocument p, CoopWorldEnduranceEnvelope got,
            bool atomicOk, bool schemaOk, bool corruptFallbackOk, long bytes)
        {
            var appOk = got?.Appearance != null && got.Appearance.Name == exp.Appearance.Name && got.Appearance.OutfitPreset == exp.Appearance.OutfitPreset && got.Appearance.JacketIdx == exp.Appearance.JacketIdx;
            var invOk = got != null && got.Cash == exp.Cash && got.InventoryItems.Count == 2 && got.InventoryItems[1].Quantity == 45 && got.EquippedWeaponId == exp.EquippedWeaponId;
            var vehOk = got != null && got.Vehicles.Count == 1 && got.Vehicles[0].VehicleId == 42 && got.Vehicles[0].DriverPeerId == 2 && got.Vehicles[0].HpPct == 92 && MathF.Abs(got.Vehicles[0].Fuel - 78.5f) < 0.01f;
            var fortOk = got != null && got.Fortifications.Count == 1 && got.Fortifications[0].Hp == 65 && got.PerimeterPowered && p?.Fortifications?.Barricades?.Count == 1;
            var obOk = got?.Outbreak?.HeatCells != null && got.Outbreak.ActiveCells == 3 && MathF.Abs(got.Outbreak.PeakHeat - 0.91f) < 0.001f && MathF.Abs(got.Outbreak.HeatCells[142] - 0.91f) < 0.001f;
            var facOk = got?.FactionStandings != null && got.FactionStandings.TryGetValue("Ironhaven", out var ih) && ih == 45 && got.FactionStandings.TryGetValue("Bandits", out var bn) && bn == -80 && got.WantedStars == 2;
            var twOk = got != null && p != null && got.Day == 4 && got.Weather == "storm" && MathF.Abs(got.SimHours - 17.25f) < 0.001f && p.Weather == "storm";
            var ok = atomicOk && schemaOk && corruptFallbackOk && appOk && invOk && vehOk && fortOk && obOk && facOk && twOk;
            return new SaveEnduranceRoundTripResult
            {
                Ok = ok, AtomicWriteOk = atomicOk, SchemaValidationOk = schemaOk, CorruptFallbackOk = corruptFallbackOk,
                AppearanceFidelityOk = appOk, InventoryFidelityOk = invOk, VehicleFidelityOk = vehOk,
                FortificationFidelityOk = fortOk, OutbreakFidelityOk = obOk, FactionFidelityOk = facOk,
                TimeWeatherFidelityOk = twOk, BytesWritten = bytes, Error = ok ? "" : "save endurance fidelity or guard check failed"
            };
        }

        private static bool ValidatePrimaryFile(string path, out string schemaFound, out string error)
        {
            schemaFound = ""; error = "";
            if (!File.Exists(path)) { error = "file not found"; return false; }
            try
            {
                var doc = JsonSerializer.Deserialize<GodotWorldSaveDocument>(File.ReadAllText(path, Utf8NoBom), ReadOpts);
                if (doc == null) { error = "null save document"; return false; }
                schemaFound = doc.Schema ?? "";
                if (!string.Equals(doc.Schema, GodotWorldSaveArchive.SchemaVersion, StringComparison.Ordinal))
                { error = $"unsupported schema '{schemaFound}' (expected '{GodotWorldSaveArchive.SchemaVersion}')"; return false; }
                if (doc.Day < 1 || string.IsNullOrWhiteSpace(doc.Weather) || doc.Playtest == null || doc.Fortifications == null || doc.Outbreak == null)
                { error = "missing required world state sections"; return false; }
                return true;
            }
            catch (Exception ex) { error = $"corrupt json: {ex.Message}"; return false; }
        }

        private static bool ValidateCompanionFile(string path, out CoopWorldEnduranceEnvelope env)
        {
            env = null;
            if (!File.Exists(path)) return false;
            try
            {
                env = JsonSerializer.Deserialize<CoopWorldEnduranceEnvelope>(File.ReadAllText(path, Utf8NoBom), ReadOpts);
                if (env == null || !string.Equals(env.Schema, CompanionSchemaVersion, StringComparison.Ordinal)) return false;
                return string.Equals(env.PayloadHash, ComputePayloadHash(env), StringComparison.Ordinal);
            }
            catch { env = null; return false; }
        }

        public static string ComputePayloadHash(CoopWorldEnduranceEnvelope e)
        {
            ulong h = 14695981039346656037UL;
            void MixStr(string s) { if (s == null) return; for (var i = 0; i < s.Length; i++) h = (h ^ s[i]) * 1099511628211UL; }
            void MixLong(long v) { h = (h ^ (ulong)v) * 1099511628211UL; }
            MixStr(e.Schema); MixStr(e.Slot); MixStr(e.Appearance?.Name); MixStr(e.Appearance?.OutfitPreset);
            MixLong(e.Cash); MixLong(e.InventoryItems?.Count ?? 0); MixLong(e.Vehicles?.Count ?? 0);
            MixLong(e.Fortifications?.Count ?? 0); MixLong(e.Outbreak?.ActiveCells ?? 0);
            MixLong(e.FactionStandings?.Count ?? 0); MixLong(e.WantedStars); MixLong(e.Day); MixStr(e.Weather);
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }

        private static bool CopyAtomic(string src, string dst)
        {
            try { WriteAtomicUtf8(dst, File.ReadAllText(src, Utf8NoBom)); return true; }
            catch { return false; }
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
        }
    }
}
