// GodotWorldLootSystem.AreaLoot.cs — Room-scoped Scavenging-skill Area Loot collection,
// cross-wall room containment enforcement (via GodotInteriorDresser.AreWorldPointsInSameActiveRoom),
// duration scaling, and unified multi-container Area Loot session transfers.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public readonly struct AreaLootItemEntry
    {
        public readonly WorldLootContainer SourceContainer;
        public readonly int ItemIndexInSource;
        public readonly ItemInstance Instance;

        public AreaLootItemEntry(WorldLootContainer sourceContainer, int itemIndexInSource, ItemInstance instance)
        {
            SourceContainer = sourceContainer;
            ItemIndexInSource = itemIndexInSource;
            Instance = instance;
        }
    }

    public sealed class AreaLootSession
    {
        public string Title = "ROOM AREA LOOT";
        public int ScavengingLevel = 1;
        public Vector3 AnchorPos;
        public bool AnyTheft;
        public readonly List<WorldLootContainer> Containers = new(16);
        public readonly List<AreaLootItemEntry> Items = new(64);
    }

    public sealed partial class GodotWorldLootSystem
    {
        public const float OutdoorAreaLootRadiusM = 6.5f;
        public const float IndoorRoomAreaLootMaxRadiusM = 16.0f;

        private readonly AreaLootSession _areaSession = new();

        internal Func<float, float, float, float, bool> SameRoomPredicateOverride { get; set; }

        public AreaLootSession ActiveAreaLootSession { get; private set; }

        // Scales cleanly from ~1.05 s/container at Lv 1 -> ~0.65 s at Lv 10 -> ~0.28 s at Lv 50+ (clamped [0.65 .. 8.5] s).
        public static float ComputeAreaLootDurationSec(int containerCount, int scavengingLevel)
        {
            var count = Math.Max(1, containerCount);
            var lv = Math.Clamp(scavengingLevel, 1, 100);
            float perContainer;
            if (lv <= 10)
                perContainer = 1.05f - 0.40f * ((lv - 1) / 9f);
            else if (lv <= 50)
                perContainer = 0.65f - 0.37f * ((lv - 10) / 40f);
            else
                perContainer = 0.28f - 0.06f * ((lv - 50) / 50f);
            return Math.Clamp(count * perContainer, 0.65f, 8.5f);
        }

        public bool AreWorldPointsInSameRoom(float ax, float az, float bx, float bz, int playerBuildingIndex = -1)
        {
            if (SameRoomPredicateOverride != null) return SameRoomPredicateOverride(ax, az, bx, bz);
            if (_host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser
                && dresser.HasActiveCutawayFrame
                && (playerBuildingIndex < 0 || dresser.ActiveCutawayBuildingIndex == playerBuildingIndex))
                return dresser.AreWorldPointsInSameActiveRoom(ax, az, bx, bz);
            return true;
        }

        public bool IsContainerInPlayerRoomOrOutdoorScope(WorldLootContainer c, Vector3 playerPos, int playerBuildingIndex)
        {
            if (c == null) return false;
            if (MathF.Abs(c.WorldPos.Y - playerPos.Y) > MaxVerticalInteractDeltaM) return false;
            if (playerBuildingIndex >= 0)
            {
                if (c.BuildingIndex >= 0 && c.BuildingIndex != playerBuildingIndex) return false;
                if (c.BuildingIndex < 0 && !c.IsCorpse) return false;
                return AreWorldPointsInSameRoom(playerPos.X, playerPos.Z, c.WorldPos.X, c.WorldPos.Z, playerBuildingIndex);
            }
            return c.BuildingIndex < 0;
        }

        public int CollectRoomAreaLootContainers(
            Vector3 playerPos,
            List<WorldLootContainer> dest,
            int? playerBuildingIndexOverride = null,
            bool includeEmpty = false)
        {
            if (dest == null) return 0;
            dest.Clear();
            var playerBldgIdx = playerBuildingIndexOverride ?? ResolvePlayerBuildingIndex(playerPos);
            var maxDist = playerBldgIdx >= 0 ? IndoorRoomAreaLootMaxRadiusM : OutdoorAreaLootRadiusM;
            var maxDistSq = maxDist * maxDist;

            for (var i = 0; i < _containers.Count; i++)
            {
                var c = _containers[i];
                if (!includeEmpty && IsContainerEmpty(c)) continue;
                if (!IsContainerInPlayerRoomOrOutdoorScope(c, playerPos, playerBldgIdx)) continue;
                var dx = c.WorldPos.X - playerPos.X;
                var dz = c.WorldPos.Z - playerPos.Z;
                if (dx * dx + dz * dz <= maxDistSq) dest.Add(c);
            }

            SortContainersByDistanceXZ(dest, playerPos.X, playerPos.Z);
            return dest.Count;
        }

        public AreaLootSession OpenAreaLootSession(
            IReadOnlyList<WorldLootContainer> containers,
            Vector3 anchorPos,
            int scavengingLevel,
            string title = null)
        {
            _openContainerId = null;
            _areaSession.Containers.Clear();
            _areaSession.Items.Clear();
            _areaSession.AnchorPos = anchorPos;
            _areaSession.ScavengingLevel = Math.Clamp(scavengingLevel, 1, 100);
            _areaSession.AnyTheft = false;

            if (containers != null)
            {
                for (var i = 0; i < containers.Count; i++)
                {
                    var c = containers[i];
                    if (c == null) continue;
                    EnsureGenerated(c);
                    _visuals.MarkContainerOpened(c.Id);
                    _areaSession.Containers.Add(c);
                }
            }

            _areaSession.Title = !string.IsNullOrWhiteSpace(title)
                ? title
                : $"ROOM AREA LOOT ({_areaSession.Containers.Count} CONTAINERS)";
            RebuildAreaLootSessionItems();
            ActiveAreaLootSession = _areaSession;
            PlayAudioCue("loot_open", anchorPos);
            return _areaSession;
        }

        public bool TakeAreaLootItem(int flatIndex, out string toast)
        {
            toast = "";
            if (ActiveAreaLootSession == null || flatIndex < 0 || flatIndex >= ActiveAreaLootSession.Items.Count)
            {
                toast = "Item slot empty";
                return false;
            }
            var entry = ActiveAreaLootSession.Items[flatIndex];
            var ok = TakeItem(entry.SourceContainer.Id, entry.ItemIndexInSource, out toast);
            RebuildAreaLootSessionItems();
            if (ActiveAreaLootSession.Items.Count == 0) ActiveAreaLootSession = null;
            return ok;
        }

        public int TakeAllFromAreaLoot(out string toast)
        {
            toast = "";
            if (ActiveAreaLootSession == null || ActiveAreaLootSession.Containers.Count == 0)
            {
                toast = "Area loot empty";
                ActiveAreaLootSession = null;
                return 0;
            }

            var totalStacks = 0;
            var totalQty = 0;
            var skippedFull = 0;
            var touchedContainers = 0;
            var anyTheft = false;
            var anchor = ActiveAreaLootSession.AnchorPos;

            for (var cIdx = 0; cIdx < ActiveAreaLootSession.Containers.Count; cIdx++)
            {
                var c = ActiveAreaLootSession.Containers[cIdx];
                if (c?.Container == null || c.Container.Contents.Count == 0) continue;
                var takenHere = TransferAllFromSingleContainerSilent(c, ref totalQty, ref skippedFull);
                if (takenHere <= 0) continue;
                totalStacks += takenHere;
                touchedContainers++;
                if (c.TheftDecision.IsTheft) anyTheft = true;
            }

            RebuildAreaLootSessionItems();
            if (ActiveAreaLootSession.Items.Count == 0) ActiveAreaLootSession = null;

            if (totalStacks <= 0)
            {
                toast = skippedFull > 0 ? "Inventory full" : "All containers in room are empty";
                return 0;
            }

            var tag = anyTheft ? "[STOLEN] " : "";
            var rem = skippedFull > 0 ? $" ({skippedFull} left — full)" : "";
            toast = $"{tag}Area Looted {totalStacks} stack(s) ({totalQty} items) from {touchedContainers} container(s){rem}";
            EmitLootFeedback(anchor, $"+{totalQty} ROOM LOOTED");
            PlayAudioCue("loot_open", anchor);
            return totalStacks;
        }

        public void CloseAreaLootSession() => ActiveAreaLootSession = null;

        private void RebuildAreaLootSessionItems()
        {
            _areaSession.Items.Clear();
            _areaSession.AnyTheft = false;
            for (var i = 0; i < _areaSession.Containers.Count; i++)
            {
                var c = _areaSession.Containers[i];
                if (c?.Container == null) continue;
                var contents = c.Container.Contents;
                if (contents.Count > 0 && c.TheftDecision.IsTheft) _areaSession.AnyTheft = true;
                for (var j = 0; j < contents.Count; j++)
                    _areaSession.Items.Add(new AreaLootItemEntry(c, j, contents[j]));
            }
        }

        private int TransferAllFromSingleContainerSilent(WorldLootContainer entry, ref int totalQty, ref int skippedFull)
        {
            var contents = entry.Container.Contents;
            _scratchPriority.Clear();
            for (var i = 0; i < contents.Count; i++) _scratchPriority.Add(contents[i]);
            _scratchPriority.Sort(CompareLootPriority);

            var taken = 0;
            for (var i = 0; i < _scratchPriority.Count; i++)
            {
                var inst = _scratchPriority[i];
                if (!TryTransferItemToPlayer(entry, inst, out _)) { skippedFull++; continue; }
                _scratchRemoved.Clear();
                if (entry.Container.TryRemoveInstance(inst.InstanceId, inst.Quantity, _scratchRemoved))
                {
                    taken++;
                    totalQty += inst.Quantity;
                }
            }
            return taken;
        }

        private static void SortContainersByDistanceXZ(List<WorldLootContainer> list, float px, float pz)
        {
            for (var i = 1; i < list.Count; i++)
            {
                var key = list[i];
                var keyD2 = (key.WorldPos.X - px) * (key.WorldPos.X - px) + (key.WorldPos.Z - pz) * (key.WorldPos.Z - pz);
                var j = i - 1;
                while (j >= 0)
                {
                    var cur = list[j];
                    var curD2 = (cur.WorldPos.X - px) * (cur.WorldPos.X - px) + (cur.WorldPos.Z - pz) * (cur.WorldPos.Z - pz);
                    if (curD2 <= keyD2) break;
                    list[j + 1] = cur;
                    j--;
                }
                list[j + 1] = key;
            }
        }
    }
}
