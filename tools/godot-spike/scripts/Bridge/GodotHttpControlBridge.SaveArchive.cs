// GodotHttpControlBridge.SaveArchive.cs — Hardened HTTP endpoints for G14/L19 Unified World Save Archive
// (GET /world/saves, POST /world/save, POST /world/load, POST /world/delete, POST /world/validate,
// POST /world/endurance-test) with atomic .bak guards, schema validation, corrupt-slot recovery, and
// 7-domain fidelity companion persistence marshaled on Godot's main thread.

using System;
using System.Text.Json;
using Zombera.GodotSpike.CoopSync;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleSaveArchiveRoute(PendingRequest req)
        {
            if (!req.Path.StartsWith("/world/", StringComparison.Ordinal))
                return false;

            var archive = _host?.WorldSaveArchive;
            if (archive == null || !archive.IsInitialized)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"world save archive unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/world/saves") { HandleWorldSavesList(req, archive); return true; }
            if (req.Method == "POST" && req.Path == "/world/save") { HandleWorldSave(req, archive); return true; }
            if (req.Method == "POST" && req.Path == "/world/load") { HandleWorldLoad(req, archive); return true; }
            if (req.Method == "POST" && req.Path == "/world/delete") { HandleWorldDelete(req, archive); return true; }
            if (req.Method == "POST" && req.Path == "/world/validate") { HandleWorldValidate(req, archive); return true; }
            if (req.Method == "POST" && req.Path == "/world/endurance-test") { HandleWorldEnduranceTest(req, archive); return true; }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown world save endpoint\"}");
            return true;
        }

        private static void HandleWorldSavesList(PendingRequest req, GodotWorldSaveArchive archive)
        {
            var slots = archive.ListSlots();
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true,
                schema = GodotWorldSaveArchive.SchemaVersion,
                companionSchema = GodotCoopSaveEndurance.CompanionSchemaVersion,
                saveDir = archive.SaveDirectory,
                count = slots.Count,
                slots
            }));
        }

        private void HandleWorldSave(PendingRequest req, GodotWorldSaveArchive archive)
        {
            if (!TryParseBodyJson(req.Body, out var doc, out var parseErr))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = parseErr }));
                return;
            }
            using (doc)
            {
                var root = doc.RootElement;
                var slot = ReadString(root, "slot");
                var scenario = ReadString(root, "scenario");
                var safeSlot = GodotWorldSaveArchive.SanitizeSlot(slot);

                // Atomically preserve prior valid slot as .bak before overwriting.
                var backupCreated = GodotCoopSaveEndurance.BackupValidSlotIfExists(archive.SaveDirectory, safeSlot);
                var res = archive.SaveSlot(safeSlot, scenario);
                var companionBytes = res.Ok ? GodotCoopSaveEndurance.CaptureAndWriteCompanion(_host, archive.SaveDirectory, res.Slot) : 0L;
                var validation = res.Ok ? GodotCoopSaveEndurance.ValidateArchiveSlot(archive.SaveDirectory, res.Slot) : null;
                var atomicVerified = res.Ok && validation != null && validation.Ok && !validation.HasLeftoverTmp;

                req.CompleteJson(atomicVerified ? 200 : 500, JsonSerializer.Serialize(new
                {
                    ok = atomicVerified,
                    slot = res.Slot,
                    path = res.Path,
                    bytes = res.Bytes,
                    companionBytes,
                    schema = GodotWorldSaveArchive.SchemaVersion,
                    backupCreated,
                    atomicVerified,
                    error = atomicVerified ? "" : (string.IsNullOrEmpty(res.Error) ? validation?.Error ?? "post-save validation failed" : res.Error),
                    summary = res.Summary
                }));
            }
        }

        private void HandleWorldLoad(PendingRequest req, GodotWorldSaveArchive archive)
        {
            if (!TryParseBodyJson(req.Body, out var doc, out var parseErr))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = parseErr }));
                return;
            }
            using (doc)
            {
                var root = doc.RootElement;
                var slot = ReadString(root, "slot");
                var allowFallback = ReadBool(root, "fallbackToLatestValid", false);
                if (string.IsNullOrWhiteSpace(slot))
                {
                    req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing slot\"}");
                    return;
                }

                var safeSlot = GodotWorldSaveArchive.SanitizeSlot(slot);
                var val = GodotCoopSaveEndurance.ValidateArchiveSlot(archive.SaveDirectory, safeSlot);
                var fallbackUsed = false;
                var fallbackReason = "";
                var effectiveSlot = safeSlot;

                if (!val.Ok && !TryResolveCorruptLoadFallback(archive, safeSlot, allowFallback, ref effectiveSlot, out fallbackUsed, out fallbackReason))
                {
                    var code = val.PrimaryExists ? 422 : 404;
                    req.CompleteJson(code, JsonSerializer.Serialize(new
                    {
                        ok = false, slot = safeSlot, corrupt = val.PrimaryExists,
                        schemaValid = val.SchemaValid, schemaFound = val.SchemaFound, schemaExpected = val.SchemaExpected,
                        hasValidBackup = val.HasValidBackup, errorCode = val.ErrorCode, error = val.Error
                    }));
                    return;
                }

                var res = archive.LoadSlot(effectiveSlot);
                var companionRestored = res.Ok && GodotCoopSaveEndurance.TryRestoreCompanion(_host, archive.SaveDirectory, effectiveSlot);
                req.CompleteJson(res.Ok ? 200 : 404, JsonSerializer.Serialize(new
                {
                    ok = res.Ok, slot = res.Slot, path = res.Path, bytes = res.Bytes,
                    schemaValid = true, fallbackUsed, fallbackReason, companionRestored,
                    error = res.Error, summary = res.Summary
                }));
            }
        }

        private static bool TryResolveCorruptLoadFallback(
            GodotWorldSaveArchive archive, string safeSlot, bool allowLatestFallback,
            ref string effectiveSlot, out bool fallbackUsed, out string fallbackReason)
        {
            fallbackUsed = false;
            fallbackReason = "";
            if (GodotCoopSaveEndurance.TryRecoverCorruptSlot(archive.SaveDirectory, safeSlot, out var bakReason))
            {
                fallbackUsed = true;
                fallbackReason = bakReason;
                return true;
            }
            if (!allowLatestFallback) return false;
            var validSlots = archive.ListSlots();
            if (validSlots.Count == 0) return false;
            effectiveSlot = validSlots[0].Slot;
            fallbackUsed = true;
            fallbackReason = $"fallback_latest_valid:{effectiveSlot}";
            return true;
        }

        private static void HandleWorldDelete(PendingRequest req, GodotWorldSaveArchive archive)
        {
            if (!TryParseBodyJson(req.Body, out var doc, out var parseErr))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = parseErr }));
                return;
            }
            using (doc)
            {
                var slot = ReadString(doc.RootElement, "slot");
                if (string.IsNullOrWhiteSpace(slot))
                {
                    req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing slot\"}");
                    return;
                }
                var safeSlot = GodotWorldSaveArchive.SanitizeSlot(slot);
                var deleted = archive.DeleteSlot(safeSlot);
                GodotCoopSaveEndurance.DeleteCompanionAndBackups(archive.SaveDirectory, safeSlot);
                req.CompleteJson(deleted ? 200 : 404, JsonSerializer.Serialize(new { ok = deleted, slot = safeSlot, deleted }));
            }
        }

        private static void HandleWorldValidate(PendingRequest req, GodotWorldSaveArchive archive)
        {
            if (!TryParseBodyJson(req.Body, out var doc, out var parseErr))
            {
                req.CompleteJson(400, JsonSerializer.Serialize(new { ok = false, error = parseErr }));
                return;
            }
            using (doc)
            {
                var slot = ReadString(doc.RootElement, "slot");
                if (string.IsNullOrWhiteSpace(slot))
                {
                    req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing slot\"}");
                    return;
                }
                var val = GodotCoopSaveEndurance.ValidateArchiveSlot(archive.SaveDirectory, GodotWorldSaveArchive.SanitizeSlot(slot));
                req.CompleteJson(val.Ok ? 200 : (val.PrimaryExists ? 422 : 404), JsonSerializer.Serialize(val));
            }
        }

        private static void HandleWorldEnduranceTest(PendingRequest req, GodotWorldSaveArchive archive)
        {
            var res = GodotCoopSaveEndurance.RunAtomicSaveRoundTripTest(archive);
            req.CompleteJson(res.Ok ? 200 : 500, JsonSerializer.Serialize(res));
        }

        private static bool TryParseBodyJson(string body, out JsonDocument doc, out string error)
        {
            doc = null;
            error = "";
            try
            {
                doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                return true;
            }
            catch (JsonException ex)
            {
                error = $"invalid json body: {ex.Message}";
                return false;
            }
        }
    }
}
