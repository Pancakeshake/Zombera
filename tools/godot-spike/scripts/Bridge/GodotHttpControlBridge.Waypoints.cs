// GodotHttpControlBridge.Waypoints.cs — Milestone G30 HTTP bridge endpoints for GPS
// Waypoint navigation: GET/POST /waypoint/set, GET/POST /waypoint/clear, GET /waypoint/state,
// POST /waypoint/rally, POST /waypoint/quick-travel.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleWaypointRoute(PendingRequest req)
        {
            if (req.Path == "/waypoint/state" && req.Method == "GET") { HandleWaypointState(req); return true; }
            if (req.Path == "/waypoint/set" && (req.Method == "GET" || req.Method == "POST")) { HandleWaypointSet(req); return true; }
            if (req.Path == "/waypoint/clear" && (req.Method == "GET" || req.Method == "POST")) { HandleWaypointClear(req); return true; }
            if (req.Path == "/waypoint/rally" && req.Method == "POST") { HandleWaypointRally(req); return true; }
            if (req.Path == "/waypoint/quick-travel" && req.Method == "POST") { HandleWaypointQuickTravel(req); return true; }
            return false;
        }

        private void HandleWaypointState(PendingRequest req)
        {
            var wp = _host.Waypoints;
            var origin = ResolveWaypointOriginXZ();
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true,
                hasWaypoint = wp.HasWaypoint,
                label = wp.Label,
                category = wp.Category,
                x = Math.Round(wp.WorldPos.X, 1),
                y = Math.Round(wp.WorldPos.Y, 1),
                z = Math.Round(wp.WorldPos.Z, 1),
                distanceM = Math.Round(wp.ComputeDistanceMetersXZ(origin), 1),
                bearingDeg = Mathf.RoundToInt(wp.ComputeBearingDegXZ(origin)) % 360,
                quickTargetsCount = wp.QuickTargets.Count
            }));
        }

        private void HandleWaypointSet(PendingRequest req)
        {
            var wp = _host.Waypoints;
            var q = ParseQueryMap(req.Query);
            string preset = q.TryGetValue("preset", out var qp) ? qp : null;
            string label = q.TryGetValue("label", out var ql) ? ql : null;
            string category = q.TryGetValue("category", out var qc) ? qc : null;
            float? x = TryParseQueryFloat(q, "x"), z = TryParseQueryFloat(q, "z");

            if (!string.IsNullOrWhiteSpace(req.Body))
            {
                using var doc = JsonDocument.Parse(req.Body);
                var r = doc.RootElement;
                preset ??= ReadString(r, "preset");
                label ??= ReadString(r, "label");
                category ??= ReadString(r, "category");
                x ??= ReadNullableFloat(r, "x");
                z ??= ReadNullableFloat(r, "z");
            }

            if (!string.IsNullOrWhiteSpace(preset))
            {
                if (!wp.TrySelectPreset(preset, ResolveWaypointOriginXZ(), out _))
                { req.CompleteJson(404, "{\"ok\":false,\"error\":\"preset not found\"}"); return; }
                HandleWaypointState(req);
                return;
            }
            if (!x.HasValue || !z.HasValue)
            { req.CompleteJson(400, "{\"ok\":false,\"error\":\"missing x,z or preset\"}"); return; }

            wp.SetWaypointXZ(x.Value, z.Value, label ?? "GPS Waypoint", category ?? "Custom");
            HandleWaypointState(req);
        }

        private void HandleWaypointClear(PendingRequest req)
        {
            _host.Waypoints.ClearWaypoint();
            req.CompleteJson(200, "{\"ok\":true,\"hasWaypoint\":false}");
        }

        private void HandleWaypointRally(PendingRequest req)
        {
            var ok = _host.Waypoints.RallySquadToWaypoint(out var toast);
            req.CompleteJson(ok ? 200 : 400, JsonSerializer.Serialize(new { ok, toast }));
        }

        private void HandleWaypointQuickTravel(PendingRequest req)
        {
            var ok = _host.Waypoints.QuickTravelToWaypoint(out var toast);
            req.CompleteJson(ok ? 200 : 400, JsonSerializer.Serialize(new { ok, toast }));
        }

        private Vector2 ResolveWaypointOriginXZ()
        {
            var p = _host.LastFrame?.Player;
            if (p != null) return new Vector2(p.X, p.Z);
            return _host.CameraController?.TargetXZ ?? _host.CityCenter;
        }

        private static Dictionary<string, string> ParseQueryMap(string rawQuery)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(rawQuery)) return map;
            var trimmed = rawQuery.TrimStart('?');
            var parts = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                var eq = parts[i].IndexOf('=');
                if (eq <= 0) continue;
                var k = Uri.UnescapeDataString(parts[i].Substring(0, eq));
                var v = Uri.UnescapeDataString(parts[i].Substring(eq + 1).Replace('+', ' '));
                map[k] = v;
            }
            return map;
        }

        private static float? TryParseQueryFloat(Dictionary<string, string> map, string key) =>
            map.TryGetValue(key, out var raw) && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
