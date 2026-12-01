// GodotHttpControlBridge.Events.cs — G17 HTTP control endpoints for Dynamic World Event
// Director & Emergency Radio Dispatch Feed (GET /events/feed, POST /events/trigger).

using System;
using System.Text.Json;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleEventsRoute(PendingRequest req)
        {
            if (!req.Path.StartsWith("/events/", StringComparison.Ordinal))
                return false;

            var events = _host?.WorldEvents;
            if (events == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"world event director unavailable\"}");
                return true;
            }

            if (req.Method == "GET" && req.Path == "/events/feed")
            {
                req.CompleteJson(200, JsonSerializer.Serialize(events.GetFeedSnapshot(), CoopJsonOpts));
                return true;
            }

            if (req.Method == "POST" && req.Path == "/events/trigger")
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
                var root = doc.RootElement;
                var typeStr = ReadString(root, "type") ?? "supply_drop";
                if (!events.TryParseEventKind(typeStr, out var kind))
                {
                    req.CompleteJson(400, "{\"ok\":false,\"error\":\"unknown event type; expected supply_drop|horde_surge|trader_caravan|storm_front|nightfall_alert\"}");
                    return true;
                }

                float? x = root.TryGetProperty("x", out _) ? ReadFloat(root, "x", 0f) : null;
                float? z = root.TryGetProperty("z", out _) ? ReadFloat(root, "z", 0f) : null;
                var immediate = ReadBool(root, "immediate", true);
                var (ev, dispatch) = events.TriggerEvent(kind, x, z, immediate);

                req.CompleteJson(200, JsonSerializer.Serialize(new
                {
                    ok = true,
                    triggeredEvent = ev,
                    dispatch,
                    feed = events.GetFeedSnapshot()
                }, CoopJsonOpts));
                return true;
            }

            if (req.Method == "POST" && req.Path == "/events/claim-drop")
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
                var root = doc.RootElement;
                int? dropId = root.TryGetProperty("id", out _) ? ReadInt(root, "id", 0) : null;
                float? x = root.TryGetProperty("x", out _) ? ReadFloat(root, "x", 0f) : null;
                float? z = root.TryGetProperty("z", out _) ? ReadFloat(root, "z", 0f) : null;
                var force = ReadBool(root, "force", true);
                var immediate = ReadBool(root, "immediate", false);
                var audio = (_host.Subsystems.GameplaySystem as GodotPlaytestController)?.AudioBridge;
                var res = events.ClaimSupplyDrop(dropId, x, z, ignoreRange: force, immediate: immediate, audio: audio);

                req.CompleteJson(200, JsonSerializer.Serialize(new
                {
                    ok = res.Ok,
                    claimed = res.Claimed,
                    dropId = res.DropId,
                    lidAngleDeg = res.LidAngleDeg,
                    flareExtinguished = res.FlareExtinguished,
                    itemsTransferred = res.ItemsTransferred,
                    summary = res.Summary,
                    dispatch = res.Dispatch,
                    feed = events.GetFeedSnapshot()
                }, CoopJsonOpts));
                return true;
            }

            req.CompleteJson(404, "{\"ok\":false,\"error\":\"unknown events endpoint\"}");
            return true;
        }
    }
}
