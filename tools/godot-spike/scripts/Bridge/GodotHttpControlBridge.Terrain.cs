// GodotHttpControlBridge.Terrain.cs — Live HTTP endpoints for G8 Modifiable Terrain
// (POST /terrain/edit, GET /terrain/state, GET /terrain/export, POST /terrain/import)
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

            if (req.Method == "GET" && req.Path == "/terrain/state")
            {
                HandleTerrainState(req, landscaping);
                return true;
            }
            if (req.Method == "POST" && req.Path == "/terrain/edit")
            {
                HandleTerrainEdit(req, landscaping);
                return true;
            }
            if (req.Method == "GET" && req.Path == "/terrain/export")
            {
                req.CompleteJson(200, landscaping.GetTerrainEditsJson());
                return true;
            }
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
                ok = s.Ok,
                modifiedChunks = s.ModifiedChunks,
                dirtyTiles = s.DirtyTiles,
                editCount = s.EditCount,
                totalCutM3 = s.TotalCutM3,
                totalFillM3 = s.TotalFillM3,
                totalMovedM3 = s.TotalMovedM3,
                soilDirtUnits = s.SoilDirtUnits,
                minDeltaY = s.MinDeltaY,
                maxDeltaY = s.MaxDeltaY,
                lastRebuildMs = s.LastRebuildMs,
                navRebakeCount = s.NavRebakeCount,
                roundTripOk = s.RoundTripOk,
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
            var roundTripOk = verifyRoundTrip ? landscaping.VerifySaveRoundTrip(x, z) : landscaping.GetStateSnapshot().RoundTripOk;

            req.CompleteJson(res.Ok ? 200 : 400, JsonSerializer.Serialize(new
            {
                ok = res.Ok,
                op = res.Op,
                error = res.Error,
                x, z, radius, depth,
                cutM3 = MathF.Round(res.CutM3, 2),
                fillM3 = MathF.Round(res.FillM3, 2),
                movedM3 = MathF.Round(res.MovedM3, 2),
                minDeltaY = MathF.Round(res.MinDeltaY, 3),
                maxDeltaY = MathF.Round(res.MaxDeltaY, 3),
                rebuildMs = Math.Round(res.RebuildMs, 3),
                modifiedChunks = landscaping.ModifiedChunkCount,
                sampleY = MathF.Round(landscaping.SampleModifiedHeight(x, z), 3),
                roundTripOk
            }));
        }
    }
}
