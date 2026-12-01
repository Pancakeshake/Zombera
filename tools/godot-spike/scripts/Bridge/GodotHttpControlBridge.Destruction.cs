// GodotHttpControlBridge.Destruction.cs — Milestone G24 HTTP endpoints for inspecting and
// testing on-demand proxy building destruction (GET /destruction/state, POST /destruction/damage,
// POST /destruction/evict, POST /destruction/clear).

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleDestructionRoute(PendingRequest req)
        {
            if (!req.Path.StartsWith("/destruction/", StringComparison.Ordinal)) return false;
            var sys = _host?.DestructibleBuildings;
            if (sys == null) { req.CompleteJson(503, "{\"ok\":false,\"error\":\"destruction system unavailable\"}"); return true; }

            if (req.Method == "GET" && req.Path == "/destruction/state") { HandleDestructionState(req, sys); return true; }
            if (req.Method == "POST" && req.Path == "/destruction/damage") { HandleDestructionDamage(req, sys); return true; }
            if (req.Method == "POST" && req.Path == "/destruction/evict") { HandleDestructionEvict(req, sys); return true; }
            if (req.Method == "POST" && req.Path == "/destruction/clear") { sys.ClearAllDestruction(); req.CompleteJson(200, "{\"ok\":true}"); return true; }
            return false;
        }

        private void HandleDestructionState(PendingRequest req, GodotDestructibleBuildingSystem sys)
        {
            var saved = sys.CaptureSaveStates();
            var list = new List<object>(Math.Min(saved.Count, 32));
            for (var i = 0; i < saved.Count && i < 32; i++)
            {
                var s = saved[i];
                list.Add(new
                {
                    buildingIndex = s.BuildingIndex, x = MathF.Round(s.WorldX, 1), z = MathF.Round(s.WorldZ, 1),
                    material = s.Material.ToString(), integrity = MathF.Round(s.Integrity01, 3),
                    collapsedWalls = s.CollapsedWallCount, fullyCollapsed = s.IsFullyCollapsed,
                    damageEvents = s.DamageEvents, lastSource = s.LastDamageSource.ToString()
                });
            }
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true,
                worldBuildings = sys.WorldBuildingCount,
                damagedBuildings = sys.DamagedBuildingCount,
                activeProxies = sys.ActiveProxyCount,
                collapsedRubble = sys.CollapsedRubbleCount,
                totalDamageEvents = sys.TotalDamageEvents,
                buildings = list
            }));
        }

        private void HandleDestructionDamage(PendingRequest req, GodotDestructibleBuildingSystem sys)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var r = doc.RootElement;
            var dmg = ReadFloat(r, "damage", 150f);
            var blast = ReadFloat(r, "blastRadius", 0f);
            var srcStr = r.TryGetProperty("source", out var sp) && sp.ValueKind == JsonValueKind.String ? sp.GetString() : "PlayerMelee";
            if (!Enum.TryParse<BuildingDamageSource>(srcStr, true, out var src)) src = BuildingDamageSource.PlayerMelee;

            BuildingDamageEvent? ev;
            if (r.TryGetProperty("buildingIndex", out var bp) && bp.TryGetInt32(out var bIdx) && bIdx >= 0)
            {
                var partStr = r.TryGetProperty("part", out var pp) && pp.ValueKind == JsonValueKind.String ? pp.GetString() : "DoorEntry";
                if (!Enum.TryParse<StructuralPartKind>(partStr, true, out var part)) part = StructuralPartKind.DoorEntry;
                ev = sys.DamageBuildingByIndex(bIdx, part, dmg, src);
            }
            else
            {
                var cam = _host.CameraController?.TargetXZ ?? _host.CityCenter;
                var x = ReadFloat(r, "x", cam.X);
                var z = ReadFloat(r, "z", cam.Y);
                var y = ReadFloat(r, "y", (_host.WorldScene?.Terrain?.Sample(x, z) ?? 0f) + 1.2f);
                ev = sys.DamageBuildingAtPoint(new Vector3(x, y, z), dmg, src, blast);
            }

            if (!ev.HasValue) { req.CompleteJson(404, "{\"ok\":false,\"error\":\"no building in range\"}"); return; }
            var e = ev.Value;
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, buildingIndex = e.BuildingIndex, part = e.Part.ToString(), source = e.Source.ToString(),
                appliedDamage = MathF.Round(e.AppliedDamage, 1), remainingHp = MathF.Round(e.RemainingHp, 1),
                partBreached = e.PartBreached, buildingCollapsed = e.BuildingCollapsed,
                activeProxies = sys.ActiveProxyCount, collapsedRubble = sys.CollapsedRubbleCount
            }));
        }

        private void HandleDestructionEvict(PendingRequest req, GodotDestructibleBuildingSystem sys)
        {
            var cam = _host.CameraController?.TargetXZ ?? _host.CityCenter;
            var count = sys.EvictDistantCollapsedProxies(new Vector2(cam.X + 500f, cam.Y + 500f));
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, evicted = count, activeProxies = sys.ActiveProxyCount, collapsedRubble = sys.CollapsedRubbleCount
            }));
        }
    }
}
