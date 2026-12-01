// GodotHttpControlBridge.Loot.cs — Milestone G27 HTTP bridge endpoints for live
// Tier-1 world loot inspection and looting (GET /loot/state, POST /loot/open, POST /loot/take-all).

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleLootRoute(PendingRequest req)
        {
            if (req.Method == "GET" && req.Path == "/loot/state") { HandleLootState(req); return true; }
            if (req.Method == "POST" && req.Path == "/loot/open") { HandleLootOpen(req); return true; }
            if (req.Method == "POST" && req.Path == "/loot/take-all") { HandleLootTakeAll(req); return true; }
            return false;
        }

        private void HandleLootState(PendingRequest req)
        {
            var loot = _host.WorldLoot;
            var anchor = ResolveLootAnchorPos();
            var nearby = new List<object>();
            for (var i = 0; i < loot.Containers.Count && nearby.Count < 16; i++)
            {
                var c = loot.Containers[i];
                var d = anchor.DistanceTo(c.WorldPos);
                if (d > 45f) continue;
                nearby.Add(new
                {
                    id = c.Id, name = c.DisplayName, kind = c.Kind.ToString(), room = c.RoomType,
                    distM = Math.Round(d, 2), generated = c.LootGenerated,
                    itemCount = c.Container.Contents.Count, isTheft = c.TheftDecision.IsTheft
                });
            }
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, totalContainers = loot.ContainerCount,
                openContainerId = loot.OpenContainer?.Id ?? "",
                openContainer = loot.OpenContainer != null ? BuildContainerDto(loot, loot.OpenContainer) : null,
                nearby
            }));
        }

        private void HandleLootOpen(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var loot = _host.WorldLoot;
            var id = ReadString(doc.RootElement, "containerId");
            var maxDist = ReadFloat(doc.RootElement, "maxDist", 35f);
            var entry = !string.IsNullOrWhiteSpace(id)
                ? loot.OpenContainerById(id)
                : loot.OpenNearestContainer(ResolveLootAnchorPos(), maxDist);
            if (entry == null) { req.CompleteJson(404, "{\"ok\":false,\"error\":\"no searchable container in range\"}"); return; }
            (_host.Subsystems.GameplaySystem as GodotPlaytestController)?.LootPanel.OpenContainer(entry);
            req.CompleteJson(200, JsonSerializer.Serialize(new { ok = true, container = BuildContainerDto(loot, entry) }));
        }

        private void HandleLootTakeAll(PendingRequest req)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(req.Body) ? "{}" : req.Body);
            var loot = _host.WorldLoot;
            var id = ReadString(doc.RootElement, "containerId") ?? loot.OpenContainer?.Id;
            if (string.IsNullOrWhiteSpace(id)) { req.CompleteJson(400, "{\"ok\":false,\"error\":\"no open container\"}"); return; }

            var taken = loot.TakeAll(id, out var toast);
            (_host.Subsystems.GameplaySystem as GodotPlaytestController)?.SyncWorldRendererNow();
            var ptSnap = _host.SimHost?.GetPlaytestState();
            req.CompleteJson(200, JsonSerializer.Serialize(new
            {
                ok = true, containerId = id, takenStacks = taken, toast,
                playerCash = ptSnap?.Inventory?.Cash ?? 0,
                playerItemStacks = ptSnap?.Inventory?.Items?.Count ?? 0
            }));
        }

        private Vector3 ResolveLootAnchorPos()
        {
            var p = _host.LastFrame?.Player;
            var x = p?.X ?? _host.CameraController?.TargetXZ.X ?? _host.CityCenter.X;
            var z = p?.Z ?? _host.CameraController?.TargetXZ.Y ?? _host.CityCenter.Y;
            return new Vector3(x, _host.WorldScene?.Terrain.Sample(x, z) ?? 0f, z);
        }

        private static object BuildContainerDto(GodotWorldLootSystem loot, WorldLootContainer c)
        {
            var items = new List<object>(c.Container.Contents.Count);
            for (var i = 0; i < c.Container.Contents.Count; i++)
            {
                var inst = c.Container.Contents[i];
                loot.Catalog.TryGet(inst.DefId, out var def);
                items.Add(new
                {
                    itemId = inst.DefId, name = def?.DisplayName ?? inst.DefId,
                    qty = inst.Quantity, quality = inst.Quality.ToString(),
                    weightKg = Math.Round((def?.WeightKg ?? 0.25f) * inst.Quantity, 2)
                });
            }
            return new
            {
                id = c.Id, name = c.DisplayName, kind = c.Kind.ToString(), room = c.RoomType,
                isTheft = c.TheftDecision.IsTheft, isCorpse = c.IsCorpse, items
            };
        }
    }
}
