// GodotHttpControlBridge.Terrain.cs — Live HTTP endpoints for G8 Modifiable Terrain
// (POST /terrain/edit, GET /terrain/state, GET /terrain/export, POST /terrain/import,
// POST /terrain/undo, POST /terrain/redo, POST /terrain/demo-trench, POST /terrain/tool)
// routed onto Godot's main thread into GodotLandscapingController.

using System;
using System.Text.Json;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleTerrainRoute(PendingRequest req)
        {
            if (!req.Path.StartsWith("/terrain/", StringComparison.Ordinal))
                return false;

            var landscaping = _host?.Landscaping;
            if (landscaping == null || !landscaping.IsInitialized)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"landscaping unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/terrain/state") { HandleTerrainState(req, landscaping); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/edit") { HandleTerrainEdit(req, landscaping); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/undo") { HandleTerrainUndoRedo(req, landscaping, isUndo: true); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/redo") { HandleTerrainUndoRedo(req, landscaping, isUndo: false); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/demo-trench") { HandleTerrainDemoTrench(req, landscaping); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/fortify-trench") { HandleTerrainFortify(req, landscaping); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/dig-bunker") { HandleTerrainDigBunker(req, landscaping); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/bunker-roof") { HandleTerrainBunkerRoof(req, landscaping); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/tool") { HandleTerrainTool(req, landscaping); return true; }
            if (req.Method == "GET" && req.Path == "/terrain/export") { req.CompleteJson(200, landscaping.GetTerrainEditsJson()); return true; }
            if (req.Method == "POST" && req.Path == "/terrain/import")
            {
                var ok = landscaping.ApplyTerrainEditsJson(req.Body);
                req.CompleteJson(ok ? 200 : 400, JsonSerializer.Serialize(new { ok, state = landscaping.GetStateSnapshot() }));
                return true;
            }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown terrain endpoint\"}");
            return true;
        }

        private static void HandleTerrainState(PendingRequest req, GodotLandscapingController landscaping)
        {
            var s = landscaping.GetStateSnapshot();
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = s.Ok, modifiedChunks = s.ModifiedChunks, dirtyTiles = s.DirtyTiles, editCount = s.EditCount,
                totalCutM3 = s.TotalCutM3, totalFillM3 = s.TotalFillM3, totalMovedM3 = s.TotalMovedM3,
                soilDirtUnits = s.SoilDirtUnits, minDeltaY = s.MinDeltaY, maxDeltaY = s.MaxDeltaY,
                lastRebuildMs = s.LastRebuildMs, navRebakeCount = s.NavRebakeCount,
                roundTripOk = s.RoundTripOk, undoRedoOk = s.UndoRedoOk, bunkerOk = s.BunkerOk,
                fortifyOk = s.FortifyOk, bunkerHatchOk = s.BunkerHatchOk, bunkerRoofOpen = s.BunkerRoofOpen,
                bunkerCount = s.BunkerCount, bunkerColliders = s.BunkerColliders,
                sandbags = s.Sandbags, duckboards = s.Duckboards, stakes = s.Stakes, moatBasins = s.MoatBasins,
                canUndo = s.CanUndo, canRedo = s.CanRedo, undoCount = s.UndoCount, redoCount = s.RedoCount,
                toolActive = s.ToolActive, toolMode = s.ToolMode, brushRadius = s.BrushRadius,
                editsJsonBytes = s.EditsJsonBytes
            }));
        }

        private void HandleTerrainEdit(PendingRequest req, GodotLandscapingController landscaping)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var cam = _host.CameraController;

            var op = ReadString(root, "op") ?? "dig";
            var x = ReadFloat(root, "x", cam?.TargetXZ.X ?? _host.CityCenter.X);
            var z = ReadFloat(root, "z", cam?.TargetXZ.Y ?? _host.CityCenter.Y);
            var radius = ReadFloat(root, "radius", 4.5f);
            var depth = ReadFloat(root, "depth", 1.0f);
            var yawDeg = ReadFloat(root, "yawDeg", 0f);

            var res = landscaping.ApplyEdit(op, x, z, radius, depth, yawDeg);
            var verifyRoundTrip = root.TryGetProperty("verifyRoundTrip", out var rt) && rt.ValueKind == JsonValueKind.True;
            var snap = landscaping.GetStateSnapshot();
            var roundTripOk = verifyRoundTrip ? landscaping.VerifySaveRoundTrip(x, z) : snap.RoundTripOk;

            req.CompleteJson(res.Ok ? 200 : 400, JsonSerializer.Serialize(new
            {
                ok = res.Ok, op = res.Op, error = res.Error, x, z, radius, depth,
                cutM3 = MathF.Round(res.CutM3, 2), fillM3 = MathF.Round(res.FillM3, 2), movedM3 = MathF.Round(res.MovedM3, 2),
                minDeltaY = MathF.Round(res.MinDeltaY, 3), maxDeltaY = MathF.Round(res.MaxDeltaY, 3),
                rebuildMs = Math.Round(res.RebuildMs, 3), modifiedChunks = landscaping.ModifiedChunkCount,
                sampleY = MathF.Round(landscaping.SampleModifiedHeight(x, z), 3),
                undoCount = snap.UndoCount, redoCount = snap.RedoCount, roundTripOk
            }));
        }

        private static void HandleTerrainUndoRedo(PendingRequest req, GodotLandscapingController landscaping, bool isUndo)
        {
            var applied = isUndo ? landscaping.Undo() : landscaping.Redo();
            var s = landscaping.GetStateSnapshot();
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, action = isUndo ? "undo" : "redo", applied,
                undoCount = s.UndoCount, redoCount = s.RedoCount,
                modifiedChunks = s.ModifiedChunks, minDeltaY = s.MinDeltaY, maxDeltaY = s.MaxDeltaY,
                totalCutM3 = s.TotalCutM3, totalFillM3 = s.TotalFillM3
            }));
        }

        private void HandleTerrainDemoTrench(PendingRequest req, GodotLandscapingController landscaping)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var cam = _host.CameraController;
            var x = ReadFloat(root, "x", cam?.TargetXZ.X ?? _host.CityCenter.X);
            var z = ReadFloat(root, "z", cam?.TargetXZ.Y ?? _host.CityCenter.Y);

            var res = landscaping.ApplyDemoTrench(x, z);
            var s = landscaping.GetStateSnapshot();
            req.CompleteJson(res.Ok ? 200 : 500, JsonSerializer.Serialize(new
            {
                ok = res.Ok, op = res.Op, x, z,
                cutM3 = MathF.Round(res.CutM3, 2), fillM3 = MathF.Round(res.FillM3, 2), movedM3 = MathF.Round(res.MovedM3, 2),
                minDeltaY = MathF.Round(res.MinDeltaY, 3), maxDeltaY = MathF.Round(res.MaxDeltaY, 3),
                rebuildMs = Math.Round(res.RebuildMs, 3), modifiedChunks = s.ModifiedChunks,
                undoCount = s.UndoCount, redoCount = s.RedoCount
            }));
        }

        private void HandleTerrainFortify(PendingRequest req, GodotLandscapingController landscaping)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var cam = _host.CameraController;
            var x = ReadFloat(root, "x", cam?.TargetXZ.X ?? _host.CityCenter.X);
            var z = ReadFloat(root, "z", cam?.TargetXZ.Y ?? _host.CityCenter.Y);
            var radius = ReadFloat(root, "radius", 13f);
            var res = landscaping.FortifyTrench(x, z, radius);
            req.CompleteJson(res.Ok ? 200 : 500, JsonSerializer.Serialize(new
            {
                ok = res.Ok, x, z, radius, sandbags = res.Sandbags, duckboards = res.Duckboards,
                stakes = res.Stakes, moatBasins = res.MoatBasins, colliders = res.Colliders
            }));
        }

        private static void HandleTerrainBunkerRoof(PendingRequest req, GodotLandscapingController landscaping)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var open = ReadNullableBool(root, "open") ?? !landscaping.GetStateSnapshot().BunkerRoofOpen;
            landscaping.SetBunkerRoofCutaway(open);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, open, bunkerRoofOpen = landscaping.GetStateSnapshot().BunkerRoofOpen }));
        }

        private void HandleTerrainDigBunker(PendingRequest req, GodotLandscapingController landscaping)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var cam = _host.CameraController;
            var x = ReadFloat(root, "x", cam?.TargetXZ.X ?? _host.CityCenter.X);
            var z = ReadFloat(root, "z", cam?.TargetXZ.Y ?? _host.CityCenter.Y);
            var width = ReadFloat(root, "width", GodotUndergroundBunkerCarver.DefaultWidth);
            var length = ReadFloat(root, "length", GodotUndergroundBunkerCarver.DefaultLength);
            var depth = ReadFloat(root, "depth", GodotUndergroundBunkerCarver.DefaultDepth);

            var spec = landscaping.DigBunker(x, z, width, length, depth);
            var s = landscaping.GetStateSnapshot();
            req.CompleteJson(spec != null ? 200 : 500, JsonSerializer.Serialize(new
            {
                ok = spec != null, x, z,
                surfaceY = spec != null ? MathF.Round(spec.SurfaceY, 3) : 0f,
                floorY = spec != null ? MathF.Round(spec.SurfaceY - spec.Depth, 3) : 0f,
                width = spec?.Width ?? width, length = spec?.Length ?? length, depth = spec?.Depth ?? depth,
                bunkerCount = s.BunkerCount, bunkerColliders = s.BunkerColliders,
                modifiedChunks = s.ModifiedChunks, undoCount = s.UndoCount
            }));
        }

        private static void HandleTerrainTool(PendingRequest req, GodotLandscapingController landscaping)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var active = ReadNullableBool(root, "enabled") ?? ReadNullableBool(root, "active");
            var mode = ReadString(root, "mode");
            var radius = ReadNullableFloat(root, "radius");
            var depth = ReadNullableFloat(root, "depth");
            var yawDeg = ReadNullableFloat(root, "yawDeg");

            if (!active.HasValue && mode == null && !radius.HasValue && !depth.HasValue && !yawDeg.HasValue)
                active = !landscaping.SculptTool.IsActive;

            landscaping.SculptTool.Configure(active, mode, radius, depth, yawDeg);
            var t = landscaping.SculptTool;
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, enabled = t.IsActive, active = t.IsActive, mode = t.ActiveMode, radius = t.BrushRadius, depth = t.BrushDepth
            }));
        }

        private static bool? ReadNullableBool(JsonElement r, string k) =>
            r.TryGetProperty(k, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False)
                ? el.GetBoolean() : null;
    }
}
