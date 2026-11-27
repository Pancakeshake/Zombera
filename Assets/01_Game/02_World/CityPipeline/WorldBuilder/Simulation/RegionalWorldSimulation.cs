using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder.Simulation
{
    /// <summary>Updates occupancy and access in saved regional POIs without moving their footprints.</summary>
    public static partial class RegionalWorldSimulation
    {
        public readonly struct Group
        {
            public readonly string Id;
            public readonly Vector2 Position;
            public readonly float Supplies;

            public Group(string id, Vector2 position, float supplies)
            {
                Id = id;
                Position = position;
                Supplies = supplies;
            }
        }

        public static void Advance(WorldState state, WorldStateChangeSet changes, long hour)
            => Advance(state, changes, hour, null);

        internal static void Advance(WorldState state, WorldStateChangeSet changes, long hour, IReadOnlyList<Group> groups)
        {
            if (state?.tiles == null || hour <= 0 || hour % 24 != 0)
                return;
            var claimed = new HashSet<string>();
            foreach (var tile in state.tiles)
                foreach (var poi in tile.pois)
                    if (!string.IsNullOrEmpty(poi?.regionalOwner))
                        claimed.Add(poi.regionalOwner);
            AdvanceUtilities(state, changes, hour);
            foreach (var tile in state.tiles)
                foreach (var poi in tile.pois)
                    AdvanceSite(poi, changes, hour, groups, claimed);
        }

        private static void AdvanceSite(PoiState poi, WorldStateChangeSet changes, long hour,
            IReadOnlyList<Group> groups, HashSet<string> claimed)
        {
            if (poi == null || poi.regionalAccessRoadId == 0 || poi.regionalLastTransitionHour >= hour ||
                !Enum.TryParse<RegionalSiteKind>(poi.archetypeId, out var kind))
                return;
            if (IsClaimable(kind))
                AdvanceOccupancy(poi, kind, hour, groups, claimed);
            else if (!AdvanceAccess(poi, kind, hour))
                return;
            poi.regionalLastTransitionHour = hour;
            changes?.UpdatedEntityIds.Add(poi.id);
        }

        private static bool IsClaimable(RegionalSiteKind kind) =>
            kind is RegionalSiteKind.SurvivorCamp or RegionalSiteKind.Farmstead or RegionalSiteKind.Cabin or
                RegionalSiteKind.FactionBase or RegionalSiteKind.TradingPost or RegionalSiteKind.Outpost;

        private static void AdvanceOccupancy(PoiState poi, RegionalSiteKind kind, long hour,
            IReadOnlyList<Group> groups, HashSet<string> claimed)
        {
            var day = hour / 24;
            if (string.IsNullOrEmpty(poi.regionalOwner))
            {
                var faction = kind is RegionalSiteKind.FactionBase or RegionalSiteKind.Outpost;
                var owner = groups == null || faction
                    ? (faction ? "bandit.raiders/" : "survivor.neutral/") + poi.id.value + "/" + day
                    : SelectGroup(groups, claimed, poi.positionXZ);
                if (string.IsNullOrEmpty(owner))
                    return;
                poi.regionalOwner = owner;
                claimed.Add(owner);
                poi.regionalStock = kind == RegionalSiteKind.TradingPost ? 72 : 48;
                poi.regionalCondition = poi.regionalCondition == 0 ? 100 : Mathf.Min(100, poi.regionalCondition + 20);
                return;
            }
            var accessPenalty = string.IsNullOrEmpty(poi.regionalHazard) && poi.regionalUtilityOutages == 0 ? 0 : 8;
            poi.regionalStock = Mathf.Max(0, poi.regionalStock - 24 - accessPenalty);
            poi.regionalCondition = Mathf.Max(0, poi.regionalCondition - 3);
            if (poi.regionalStock == 0)
                poi.regionalOwner = string.Empty;
        }

        private static string SelectGroup(IReadOnlyList<Group> groups, HashSet<string> claimed, Vector2 position)
        {
            var nearest = 3200f * 3200f;
            string owner = null;
            foreach (var group in groups)
            {
                if (string.IsNullOrEmpty(group.Id) || claimed.Contains(group.Id) || group.Supplies < 0.2f)
                    continue;
                var score = (position - group.Position).sqrMagnitude / Mathf.Max(0.2f, group.Supplies);
                if (score >= nearest)
                    continue;
                nearest = score;
                owner = group.Id;
            }
            return owner;
        }

        private static bool AdvanceAccess(PoiState poi, RegionalSiteKind kind, long hour)
        {
            var hazard = kind switch
            {
                RegionalSiteKind.BoatRamp or RegionalSiteKind.LeveePath or RegionalSiteKind.FerryLanding
                    => "High water",
                RegionalSiteKind.Overlook or RegionalSiteKind.Trailhead => "Fallen tree",
                RegionalSiteKind.Checkpoint or RegionalSiteKind.RestArea => "Abandoned vehicle",
                _ => null
            };
            if (hazard == null)
                return false;
            var key = new StableHash64(0x414343455353UL);
            key.Append(poi.id.value);
            var offset = (long)(key.Finalize() % 3);
            var requested = (hour / 24 + offset) % 3 == 2 ? hazard : string.Empty;
            if (string.Equals(poi.regionalHazard ?? string.Empty, requested, StringComparison.Ordinal))
                return false;
            poi.regionalHazard = requested;
            return true;
        }

        public static bool CanUseAccess(PoiState poi) => poi != null && string.IsNullOrEmpty(poi.regionalHazard);

        public static bool HasUndiscoveredSiteNear(WorldState state, Vector2 position, float radius)
        {
            if (state?.tiles == null || radius <= 0f)
                return false;
            var distanceSq = radius * radius;
            foreach (var tile in state.tiles)
                foreach (var poi in tile.pois)
                    if (CanDiscover(poi, position, distanceSq))
                        return true;
            return false;
        }

        public static void RevealNear(WorldState state, Vector2 position, float radius, WorldStateChangeSet changes)
        {
            if (state?.tiles == null || radius <= 0f)
                return;
            foreach (var tile in state.tiles)
                foreach (var poi in tile.pois)
                    RevealSite(poi, position, radius * radius, changes);
        }

        private static void RevealSite(PoiState poi, Vector2 position, float distanceSq, WorldStateChangeSet changes)
        {
            if (!CanDiscover(poi, position, distanceSq))
                return;
            poi.discovered = true;
            changes?.UpdatedEntityIds.Add(poi.id);
        }

        private static bool CanDiscover(PoiState poi, Vector2 position, float distanceSq) =>
            poi != null && poi.regionalAccessRoadId != 0 && !poi.discovered &&
            (poi.positionXZ - position).sqrMagnitude <= distanceSq;
    }
}
