// GodotHttpControlBridge.QaShots.cs — Live Gate 3 canonical 01..08 QA shot plan endpoint
// (GET /qa/plan) and roof cutaway trigger (POST /qa/cutaway) enabling < 8s warm HTTP
// single/subset-shot visual verification (EXP-027) with millimeter parity to GodotQaShotPlan.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleQaShotsRoute(PendingRequest req)
        {
            if (req.Method == "GET" && req.Path == "/qa/plan") { HandleQaPlan(req); return true; }
            if (req.Method == "POST" && req.Path == "/qa/cutaway") { HandleQaCutaway(req); return true; }
            if (req.Method == "POST" && req.Path == "/qa/viewport") { HandleQaViewport(req); return true; }
            return false;
        }

        private void HandleQaViewport(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var r = doc.RootElement;
            var w = r.TryGetProperty("width", out var wp) && wp.TryGetInt32(out var wv) ? Math.Clamp(wv, 320, 3840) : 1920;
            var h = r.TryGetProperty("height", out var hp) && hp.TryGetInt32(out var hv) ? Math.Clamp(hv, 240, 2160) : 1080;
            var borderless = !r.TryGetProperty("borderless", out var bp) || bp.ValueKind != JsonValueKind.False;
            DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, borderless);
            if (borderless) DisplayServer.WindowSetPosition(Vector2I.Zero);
            DisplayServer.WindowSetSize(new Vector2I(w, h));
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, width = w, height = h, borderless }));
        }

        private void HandleQaPlan(PendingRequest req)
        {
            var c = _host.CityCenter;
            var buildings = _host.WorldScene?.Buildings;
            var t = FindDensestCluster(buildings, c);
            var street = FindNearestRoadPoint(_host.WorldScene, t);
            var near = FindNearestBuilding(buildings, t);
            var big = FindCommercialBuilding(buildings, c, 450f);
            var nearPos = near >= 0 && buildings != null ? new Vector2(buildings[near].X, buildings[near].Z) : t;
            var bigPos = big >= 0 && buildings != null ? new Vector2(buildings[big].X, buildings[big].Z) : c;

            var shots = new[]
            {
                MakeShotDto("01", "01-day-overview", t, 35f, 42f, 320f, 11f, "clear", 0, "", -1),
                MakeShotDto("02", "02-street-closeup", street, 40f, 4f, 16f, 9.5f, "clear", 0, "", -1),
                MakeShotDto("03", "03-commercial-carpark", bigPos, 20f, 38f, 80f, 13f, "clear", 0, "", -1),
                MakeShotDto("04", "04-interior-cutaway", nearPos, 45f, 62f, 24f, 12f, "clear", 0, "interior", near),
                MakeShotDto("05", "05-combat-action", street, 118f, 24f, 13f, 15f, "overcast", 24, "combat", -1),
                MakeShotDto("06", "06-golden-hour", t, 250f, 16f, 200f, 17.33f, "clear", 0, "", -1),
                MakeShotDto("07", "07-storm-rain", t, 300f, 18f, 110f, 14f, "storm", 0, "", -1),
                MakeShotDto("08", "08-night-horde-260", street, 200f, 32f, 34f, 22.5f, "clear", 260, "", -1),
            };
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, cityCenter = new { x = c.X, z = c.Y }, shots }));
        }

        private void HandleQaCutaway(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var root = doc.RootElement;
            var hasEnabled = root.TryGetProperty("enabled", out var ep) && ep.ValueKind is JsonValueKind.True or JsonValueKind.False;
            var enabled = !hasEnabled || ep.GetBoolean();
            var building = ReadIntProp(root, "building", ReadIntProp(root, "buildingIndex", -1));
            var defaultFloor = hasEnabled && enabled ? 0 : int.MaxValue;
            var rawFloor = ReadIntProp(root, "floor", defaultFloor);
            var isRestore = !enabled || rawFloor < 0 || rawFloor >= 90 || rawFloor == int.MaxValue;
            var dresser = _host.Subsystems.InteriorSystem as GodotInteriorDresser;
            if (building < 0 && !isRestore)
                building = FindNearestBuildingWithin(_host.WorldScene?.Buildings, _host.CameraController?.TargetXZ ?? _host.CityCenter, 28f);
            var targetBuilding = isRestore && building < 0 ? (dresser?.ActiveCutawayBuildingIndex ?? -1) : building;
            var bCount = _host.WorldScene?.Buildings?.Count ?? 0;
            var validBuilding = targetBuilding >= 0 && targetBuilding < bCount ? targetBuilding : -1;
            var effectiveFloor = isRestore ? int.MaxValue : rawFloor;
            if (validBuilding >= 0) _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(validBuilding, effectiveFloor);
            dresser?.SyncExternalCutawayNow(isRestore ? targetBuilding : validBuilding, effectiveFloor);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, building = validBuilding, floor = rawFloor }));
        }

        private static int ReadIntProp(JsonElement el, string name, int fallback) =>
            el.TryGetProperty(name, out var prop) && prop.TryGetInt32(out var val) ? val : fallback;

        private static int FindNearestBuildingWithin(List<WorldSimBuildingMeta> buildings, Vector2 pos, float maxRadiusM)
        {
            if (buildings == null) return -1;
            var best = -1; var bestD2 = maxRadiusM * maxRadiusM;
            for (var i = 0; i < buildings.Count; i++)
            {
                var dx = buildings[i].X - pos.X; var dz = buildings[i].Z - pos.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 <= bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private static object MakeShotDto(
            string id, string name, Vector2 pos, float yaw, float pitch, float dist,
            float hour, string weather, int horde, string scenario, int cutawayBuilding) => new
            {
                id, name, x = MathF.Round(pos.X, 2), z = MathF.Round(pos.Y, 2),
                yaw, pitch, dist, hour, weather, horde, scenario, cutawayBuilding
            };

        private static Vector2 FindDensestCluster(List<WorldSimBuildingMeta> buildings, Vector2 fallback)
        {
            if (buildings == null || buildings.Count == 0) return fallback;
            const float r = 120f, r2 = r * r, invCell = 1f / 60f;
            var grid = new Dictionary<long, List<int>>(buildings.Count / 4 + 16);
            for (var i = 0; i < buildings.Count; i++)
            {
                var key = PackCell((int)MathF.Floor(buildings[i].X * invCell), (int)MathF.Floor(buildings[i].Z * invCell));
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(8);
                list.Add(i);
            }
            var best = 0; var bestCount = -1;
            for (var i = 0; i < buildings.Count; i++)
            {
                var bx = buildings[i].X; var bz = buildings[i].Z; var n = 0;
                var cx = (int)MathF.Floor(bx * invCell); var cz = (int)MathF.Floor(bz * invCell);
                for (var oz = -2; oz <= 2; oz++)
                    for (var ox = -2; ox <= 2; ox++)
                    {
                        if (!grid.TryGetValue(PackCell(cx + ox, cz + oz), out var bucket)) continue;
                        for (var k = 0; k < bucket.Count; k++)
                        {
                            var b = buildings[bucket[k]];
                            var dx = b.X - bx; var dz = b.Z - bz;
                            if (dx * dx + dz * dz < r2) n++;
                        }
                    }
                if (n > bestCount) { bestCount = n; best = i; }
            }
            return new Vector2(buildings[best].X, buildings[best].Z);
        }

        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        private static Vector2 FindNearestRoadPoint(LoadedWorldSimScene scene, Vector2 target)
        {
            if (scene == null) return target;
            var roads = scene.QueryPolylinesNear(target.X, target.Y, 240f);
            if (roads == null || roads.Count == 0) return target;
            var bestD2 = float.MaxValue;
            var best = target;
            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                for (var k = 0; k < pts.Count - 1; k++)
                {
                    var p = ClosestPointOnSeg(pts[k].x, pts[k].y, pts[k + 1].x, pts[k + 1].y, target.X, target.Y);
                    var dx = p.X - target.X; var dz = p.Y - target.Y;
                    var d2 = dx * dx + dz * dz;
                    if (d2 < bestD2) { bestD2 = d2; best = p; }
                }
            }
            return best;
        }

        private static Vector2 ClosestPointOnSeg(float ax, float az, float bx, float bz, float px, float pz)
        {
            var abx = bx - ax; var abz = bz - az;
            var len2 = abx * abx + abz * abz;
            var t = len2 > 1e-6f ? Math.Clamp(((px - ax) * abx + (pz - az) * abz) / len2, 0f, 1f) : 0f;
            return new Vector2(ax + abx * t, az + abz * t);
        }

        private static int FindNearestBuilding(List<WorldSimBuildingMeta> buildings, Vector2 pos)
        {
            if (buildings == null) return -1;
            var best = -1; var bestD2 = float.MaxValue;
            for (var i = 0; i < buildings.Count; i++)
            {
                var dx = buildings[i].X - pos.X; var dz = buildings[i].Z - pos.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private static int FindCommercialBuilding(List<WorldSimBuildingMeta> buildings, Vector2 center, float radius)
        {
            if (buildings == null) return -1;
            var best = -1; var bestScore = 0f; var r2 = radius * radius;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var dx = b.X - center.X; var dz = b.Z - center.Y;
                if (dx * dx + dz * dz > r2) continue;
                var isComm = !string.IsNullOrEmpty(b.Use)
                    && (b.Use.Contains("commerc", StringComparison.OrdinalIgnoreCase)
                        || b.Use.Contains("retail", StringComparison.OrdinalIgnoreCase)
                        || b.Use.Contains("shop", StringComparison.OrdinalIgnoreCase));
                var score = b.Width * b.Depth * (isComm ? 100f : 1f);
                if (score > bestScore) { bestScore = score; best = i; }
            }
            return best;
        }
    }
}
