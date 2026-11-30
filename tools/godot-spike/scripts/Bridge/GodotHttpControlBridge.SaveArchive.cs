// GodotHttpControlBridge.SaveArchive.cs — Live HTTP endpoints for G14 Unified World Save Archive
// (POST /world/save, POST /world/load, GET /world/saves, POST /world/delete) marshaled on Godot's main thread.

using System;
using System.Text.Json;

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
                saveDir = archive.SaveDirectory,
                count = slots.Count,
                slots
            }));
        }

        private static void HandleWorldSave(PendingRequest req, GodotWorldSaveArchive archive)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var slot = ReadString(root, "slot");
            var scenario = ReadString(root, "scenario");
            var res = archive.SaveSlot(slot, scenario);
            req.CompleteJson(res.Ok ? 200 : 500, JsonSerializer.Serialize(new
            {
                ok = res.Ok, slot = res.Slot, path = res.Path, bytes = res.Bytes, error = res.Error, summary = res.Summary
            }));
        }

        private static void HandleWorldLoad(PendingRequest req, GodotWorldSaveArchive archive)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var slot = ReadString(doc.RootElement, "slot");
            if (string.IsNullOrWhiteSpace(slot))
            {
                req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing slot\"}");
                return;
            }
            var res = archive.LoadSlot(slot);
            req.CompleteJson(res.Ok ? 200 : 404, JsonSerializer.Serialize(new
            {
                ok = res.Ok, slot = res.Slot, path = res.Path, bytes = res.Bytes, error = res.Error, summary = res.Summary
            }));
        }

        private static void HandleWorldDelete(PendingRequest req, GodotWorldSaveArchive archive)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var slot = ReadString(doc.RootElement, "slot");
            if (string.IsNullOrWhiteSpace(slot))
            {
                req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing slot\"}");
                return;
            }
            var deleted = archive.DeleteSlot(slot);
            req.CompleteJson(deleted ? 200 : 404, JsonSerializer.Serialize(new { ok = deleted, slot = GodotWorldSaveArchive.SanitizeSlot(slot), deleted }));
        }
    }
}
