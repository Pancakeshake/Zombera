// GodotWorldLootSystem.ContextAndTransfer.cs — L17 clean [E] context-interact range &
// indoor/outdoor containment priority + priority-sorted fast TakeAll / QuickTransfer helpers.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldLootSystem
    {
        public const float MaxVerticalInteractDeltaM = 2.2f;
        private readonly List<ItemInstance> _scratchPriority = new(16);
        private readonly Dictionary<string, JsonElement> _scratchGiveArgs = new(3);

        public static bool IsContainerEmpty(WorldLootContainer c) =>
            c != null && c.LootGenerated && (c.Container == null || c.Container.Contents.Count == 0);

        // Evaluates whether a container is strictly reachable by the player without wall-leakage or range overshoot.
        public static bool IsContainerContextReachable(
            WorldLootContainer c,
            Vector3 playerPos,
            float maxDist,
            int playerBuildingIndex,
            bool includeEmpty = true)
        {
            if (c == null) return false;
            if (!includeEmpty && IsContainerEmpty(c)) return false;
            if (c.BuildingIndex >= 0 && c.BuildingIndex != playerBuildingIndex) return false;
            if (MathF.Abs(c.WorldPos.Y - playerPos.Y) > MaxVerticalInteractDeltaM) return false;
            var clampedMax = MathF.Min(MathF.Max(0.1f, maxDist), DefaultInteractRadiusM);
            var dx = c.WorldPos.X - playerPos.X;
            var dz = c.WorldPos.Z - playerPos.Z;
            return dx * dx + dz * dz <= clampedMax * clampedMax;
        }

        public int ResolvePlayerBuildingIndex(Vector3 pos)
        {
            var bldgs = _host?.WorldScene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return -1;

            if (_host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser
                && dresser.ActiveCutawayBuildingIndex >= 0
                && dresser.ActiveCutawayBuildingIndex < bldgs.Count)
            {
                var ab = bldgs[dresser.ActiveCutawayBuildingIndex];
                if (IsPointInsideBuilding(ab.X, ab.Z, ab.Width, ab.Depth, ab.YawRad, pos, marginM: 0.35f))
                    return dresser.ActiveCutawayBuildingIndex;
            }

            for (var i = 0; i < bldgs.Count; i++)
            {
                var b = bldgs[i];
                if (IsPointInsideBuilding(b.X, b.Z, b.Width, b.Depth, b.YawRad, pos, marginM: 0.15f)) return i;
            }
            return -1;
        }

        // Context-aware priority finder: strictly enforces <= 2.6m, indoor/outdoor + same-room match (no cross-wall targeting), and non-empty priority.
        public WorldLootContainer FindNearestContextContainer(
            Vector3 playerPos, float maxDist, int playerBuildingIndex, bool includeEmpty = true)
        {
            var clampedMax = MathF.Min(MathF.Max(0.1f, maxDist), DefaultInteractRadiusM);
            var maxSq = clampedMax * clampedMax;
            WorldLootContainer bestNonEmpty = null;
            var bestNonEmptySq = maxSq;
            WorldLootContainer bestEmpty = null;
            var bestEmptySq = maxSq;

            for (var i = 0; i < _containers.Count; i++)
            {
                var c = _containers[i];
                if (!IsContainerInPlayerRoomOrOutdoorScope(c, playerPos, playerBuildingIndex)) continue;
                var dx = c.WorldPos.X - playerPos.X;
                var dz = c.WorldPos.Z - playerPos.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq > maxSq) continue;

                if (!IsContainerEmpty(c))
                {
                    if (dSq <= bestNonEmptySq) { bestNonEmptySq = dSq; bestNonEmpty = c; }
                }
                else if (includeEmpty && dSq <= bestEmptySq)
                {
                    bestEmptySq = dSq; bestEmpty = c;
                }
            }

            return bestNonEmpty ?? bestEmpty;
        }

        // Collects hoverable/interactable containers strictly in the player's current room (when indoors) or within outdoor reach.
        public int CollectHoverableContainers(
            Vector3 playerPos, float maxIndoorRadiusM, float maxOutdoorRadiusM, List<WorldLootContainer> dest)
        {
            if (dest == null) return 0;
            dest.Clear();
            var playerBldgIdx = ResolvePlayerBuildingIndex(playerPos);
            var maxDist = playerBldgIdx >= 0 ? maxIndoorRadiusM : maxOutdoorRadiusM;
            var maxSq = maxDist * maxDist;

            for (var i = 0; i < _containers.Count; i++)
            {
                var c = _containers[i];
                if (!IsContainerInPlayerRoomOrOutdoorScope(c, playerPos, playerBldgIdx)) continue;
                var dx = c.WorldPos.X - playerPos.X;
                var dz = c.WorldPos.Z - playerPos.Z;
                if (dx * dx + dz * dz <= maxSq) dest.Add(c);
            }
            return dest.Count;
        }

        // Fast 1-step quick-transfer: opens/generates if needed, loots high-priority essentials first, auto-closes if empty.
        public int QuickTransferAll(string containerId, out string toast)
        {
            toast = "";
            if (string.IsNullOrWhiteSpace(containerId) || !_byId.TryGetValue(containerId, out var entry))
            { toast = "Container not found"; return 0; }

            EnsureGenerated(entry);
            _visuals.MarkContainerOpened(entry.Id);
            return TransferContainerItemsPrioritized(entry, out toast);
        }

        public int QuickTransferNearest(Vector3 playerPos, out string toast, float maxDist = DefaultInteractRadiusM)
        {
            var nearest = FindNearestPromptableContainer(playerPos, maxDist);
            if (nearest == null) { toast = "No loot container in reach"; return 0; }
            return QuickTransferAll(nearest.Id, out toast);
        }

        private int TransferContainerItemsPrioritized(WorldLootContainer entry, out string toast)
        {
            var contents = entry.Container.Contents;
            if (contents.Count == 0)
            {
                toast = $"{entry.DisplayName} is empty";
                if (_openContainerId == entry.Id) _openContainerId = null;
                return 0;
            }

            _scratchPriority.Clear();
            for (var i = 0; i < contents.Count; i++) _scratchPriority.Add(contents[i]);
            _scratchPriority.Sort(CompareLootPriority);

            var takenCount = 0;
            var totalQty = 0;
            var skippedFull = 0;
            for (var i = 0; i < _scratchPriority.Count; i++)
            {
                var inst = _scratchPriority[i];
                if (!TryTransferItemToPlayer(entry, inst, out _)) { skippedFull++; continue; }
                _scratchRemoved.Clear();
                if (entry.Container.TryRemoveInstance(inst.InstanceId, inst.Quantity, _scratchRemoved))
                {
                    takenCount++;
                    totalQty += inst.Quantity;
                }
            }

            if (entry.Container.Contents.Count == 0 && _openContainerId == entry.Id) _openContainerId = null;
            if (takenCount <= 0)
            {
                toast = entry.Container.Contents.Count == 0 ? $"{entry.DisplayName} is empty" : "Inventory full";
                return 0;
            }

            var tag = entry.TheftDecision.IsTheft ? "[STOLEN] " : "";
            var rem = skippedFull > 0 ? $" ({skippedFull} left — full)" : "";
            toast = $"{tag}Looted {takenCount} stack(s) ({totalQty} items) from {entry.DisplayName}{rem}";
            EmitLootFeedback(entry.WorldPos, $"+{totalQty} LOOTED");
            PlayAudioCue("loot_open", entry.WorldPos);
            return takenCount;
        }

        private int CompareLootPriority(ItemInstance a, ItemInstance b) =>
            ItemTransferPriority(a).CompareTo(ItemTransferPriority(b));

        private int ItemTransferPriority(ItemInstance inst)
        {
            if (inst == null || _catalog == null || !_catalog.TryGet(inst.DefId, out var def)) return 5;
            return def.Category switch
            {
                ItemCategory.Medical => 0,
                ItemCategory.Ammo => 1,
                ItemCategory.Weapon => 2,
                ItemCategory.Food => 3,
                ItemCategory.Currency => 4,
                _ => 5
            };
        }

        private void AutoCloseDistantOpenContainer(Vector3 focusPos)
        {
            if (ActiveAreaLootSession != null)
            {
                var adx = ActiveAreaLootSession.AnchorPos.X - focusPos.X;
                var adz = ActiveAreaLootSession.AnchorPos.Z - focusPos.Z;
                if (adx * adx + adz * adz > 9.5f * 9.5f) ActiveAreaLootSession = null;
            }
            if (string.IsNullOrEmpty(_openContainerId)) return;
            if (!_byId.TryGetValue(_openContainerId, out var open)) { _openContainerId = null; return; }
            var dx = open.WorldPos.X - focusPos.X;
            var dz = open.WorldPos.Z - focusPos.Z;
            var maxOpenDist = 9.0f;
            if (dx * dx + dz * dz > maxOpenDist * maxOpenDist || MathF.Abs(open.WorldPos.Y - focusPos.Y) > MaxVerticalInteractDeltaM + 0.5f)
                _openContainerId = null;
        }

        private static bool IsPointInsideBuilding(
            float bx, float bz, float width, float depth, float yawRad, Vector3 pos, float marginM)
        {
            var halfW = Math.Clamp(width, 4.5f, 24f) * 0.5f + marginM;
            var halfD = Math.Clamp(depth, 4.5f, 24f) * 0.5f + marginM;
            var cs = MathF.Cos(yawRad);
            var sn = MathF.Sin(yawRad);
            var dx = pos.X - bx;
            var dz = pos.Z - bz;
            var lx = cs * dx - sn * dz;
            var lz = sn * dx + cs * dz;
            return MathF.Abs(lx) <= halfW && MathF.Abs(lz) <= halfD;
        }
    }
}
