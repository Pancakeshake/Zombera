// GodotHttpControlBridge.Fortification.cs — Live HTTP endpoints for G11 Perimeter Floodlights,
// Shelter Barricades, Generator Power Toggle & Trench-Moat Siege Rules.

using System;
using System.Text.Json;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleFortificationRoute(PendingRequest req)
        {
            if (!req.Path.StartsWith("/fortification/", StringComparison.Ordinal))
                return false;

            var fort = _host?.Fortifications;
            if (fort == null || !fort.IsInitialized)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"fortification system unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/fortification/status") { HandleFortStatus(req, fort); return true; }
            if (req.Method == "POST" && req.Path == "/fortification/deploy") { HandleFortDeploy(req, fort); return true; }
            if (req.Method == "POST" && req.Path == "/fortification/barricade") { HandleFortBarricade(req, fort); return true; }
            if (req.Method == "POST" && req.Path == "/fortification/toggle-power") { HandleFortTogglePower(req, fort); return true; }
            if (req.Method == "POST" && req.Path == "/fortification/siege-test") { HandleFortSiegeTest(req, fort); return true; }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown fortification endpoint\"}");
            return true;
        }

        private static void HandleFortStatus(PendingRequest req, GodotBaseFortificationSystem fort)
        {
            fort.SyncFromPowerGrid();
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, floodlights = fort.FloodlightCount, barricades = fort.BarricadeCount,
                isPowered = fort.IsPowered, generatorNodeId = fort.GeneratorNodeId,
                supplyWatts = fort.PowerSupplyWatts, demandWatts = fort.PowerDemandWatts,
                stakeDurability = fort.StakeDurability, barricadeHp = fort.LastBarricadeHp,
                barricadePlanks = fort.LastBarricadePlanks,
                powerToggleOk = fort.PowerToggleOk, stakeDamageOk = fort.StakeDamageOk
            }));
        }

        private void HandleFortDeploy(PendingRequest req, GodotBaseFortificationSystem fort)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var r = doc.RootElement;
            var cam = _host.CameraController;
            var tx = ReadFloat(r, "trenchX", ReadFloat(r, "x", cam?.TargetXZ.X ?? _host.CityCenter.X));
            var tz = ReadFloat(r, "trenchZ", ReadFloat(r, "z", cam?.TargetXZ.Y ?? _host.CityCenter.Y));
            var bx = ReadFloat(r, "bunkerX", tx + 22f);
            var bz = ReadFloat(r, "bunkerZ", tz + 2f);
            var count = fort.DeployPerimeterDefense(tx, tz, bx, bz);
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = count > 0, floodlights = count, barricades = fort.BarricadeCount,
                isPowered = fort.IsPowered, generatorNodeId = fort.GeneratorNodeId
            }));
        }

        private void HandleFortBarricade(PendingRequest req, GodotBaseFortificationSystem fort)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var r = doc.RootElement;
            var dmg = ReadNullableFloat(r, "damage");
            if (dmg.HasValue)
            {
                var hp = fort.DamageLastBarricade(dmg.Value);
                req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, hp, planks = fort.LastBarricadePlanks }));
                return;
            }
            var cam = _host.CameraController;
            var x = ReadFloat(r, "x", cam?.TargetXZ.X ?? _host.CityCenter.X);
            var z = ReadFloat(r, "z", cam?.TargetXZ.Y ?? _host.CityCenter.Y);
            var yawDeg = ReadFloat(r, "yawDeg", 0f);
            var total = fort.DeployBarricade(x, z, yawDeg);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = total > 0, barricades = total, hp = fort.LastBarricadeHp, planks = fort.LastBarricadePlanks }));
        }

        private static void HandleFortTogglePower(PendingRequest req, GodotBaseFortificationSystem fort)
        {
            var powered = fort.ToggleGeneratorPower();
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, isPowered = powered, generatorNodeId = fort.GeneratorNodeId,
                floodlights = fort.FloodlightCount, supplyWatts = fort.PowerSupplyWatts, demandWatts = fort.PowerDemandWatts
            }));
        }

        private void HandleFortSiegeTest(PendingRequest req, GodotBaseFortificationSystem fort)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var r = doc.RootElement;
            var cam = _host.CameraController;
            var x = ReadFloat(r, "x", cam?.TargetXZ.X ?? _host.CityCenter.X);
            var z = ReadFloat(r, "z", cam?.TargetXZ.Y ?? _host.CityCenter.Y);
            var res = fort.RunSiegeTest(x, z);
            req.CompleteJson(res.Ok ? 200 : 400, JsonSerializer.Serialize(res));
        }
    }
}
