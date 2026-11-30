// GodotHttpControlBridge.HordeBench.cs — G10 HTTP endpoints for SIMD horde benchmarking
// (POST /horde/stress-bench) and live opt-in mega-horde MultiMesh control
// (POST /horde/mega-mode, POST /horde/lure, GET /horde/status).

using System;
using System.Text.Json;
using Zombera.GodotSpike.Crowd;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleHordeBenchRoute(PendingRequest req)
        {
            if (req.Path.StartsWith("/outbreak/", StringComparison.Ordinal))
                return HandleOutbreakRoute(req);

            if (!req.Path.StartsWith("/horde/", StringComparison.Ordinal))
                return false;

            if (req.Method == "POST" && req.Path == "/horde/stress-bench")
            {
                var ticks = 60;
                var parallel = false;
                if (!string.IsNullOrWhiteSpace(req.Body))
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    ticks = ReadInt(doc.RootElement, "ticks", 60);
                    parallel = ReadBool(doc.RootElement, "parallel", false);
                }
                var report = GodotHordeStressBenchmark.Run(_host.WorldScene, _host.CityCenter, ticks, parallel);
                req.CompleteJson(200, JsonSerializer.Serialize(report, CoopJsonOpts));
                return true;
            }

            var mega = _host?.MegaHorde;
            if (mega == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"mega horde driver unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/horde/status")
            {
                req.CompleteJson(200, JsonSerializer.Serialize(mega.GetStatus(), CoopJsonOpts));
                return true;
            }

            if (req.Method == "POST" && req.Path == "/horde/mega-mode")
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
                var count = ReadInt(doc.RootElement, "count", 1000);
                req.CompleteJson(200, JsonSerializer.Serialize(mega.SetMegaMode(count), CoopJsonOpts));
                return true;
            }

            if (req.Method == "POST" && req.Path == "/horde/lure")
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
                var r = doc.RootElement;
                var x = ReadFloat(r, "x", _host.CityCenter.X);
                var z = ReadFloat(r, "z", _host.CityCenter.Y);
                req.CompleteJson(200, JsonSerializer.Serialize(mega.TriggerNoiseLure(x, z), CoopJsonOpts));
                return true;
            }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown horde endpoint\"}");
            return true;
        }

        private bool HandleOutbreakRoute(PendingRequest req)
        {
            var outbreak = _host?.OutbreakHeatmap;
            if (outbreak == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"outbreak heatmap unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/outbreak/heatmap")
            {
                req.CompleteJson(200, JsonSerializer.Serialize(outbreak.GetHeatmapSnapshot(), CoopJsonOpts));
                return true;
            }

            if (req.Method == "POST" && req.Path == "/outbreak/noise-pulse")
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
                var r = doc.RootElement;
                var x = ReadFloat(r, "x", outbreak.CenterX + 80f);
                var z = ReadFloat(r, "z", outbreak.CenterZ - 60f);
                var db = ReadFloat(r, "db", 110f);
                var label = ReadString(r, "label") ?? "Gunfire";
                var beforeSurges = outbreak.SurgeCount;
                var ev = outbreak.TriggerNoiseEvent(x, z, db, label, stepImmediately: true);
                req.CompleteJson(200, JsonSerializer.Serialize(new
                {
                    ok = true,
                    pulse = ev,
                    surgeTriggered = outbreak.SurgeCount > beforeSurges,
                    megaHordeGoalX = _host.MegaHorde?.GetStatus().GoalX ?? x,
                    megaHordeGoalZ = _host.MegaHorde?.GetStatus().GoalZ ?? z,
                    heatmap = outbreak.GetHeatmapSnapshot()
                }, CoopJsonOpts));
                return true;
            }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown outbreak endpoint\"}");
            return true;
        }
    }
}
