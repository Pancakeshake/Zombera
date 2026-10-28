using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Chooses which catalog entries may fill a commercial store-lot slot without being
    ///     squashed. A fill-exact slot scales X and Z independently, so the resulting scale
    ///     anisotropy is <c>slotAspect / yawedFootprintAspect</c>; keeping the yawed proxy
    ///     footprint aspect within <see cref="MaxAspectRatio"/> of the slot aspect bounds it.
    ///     Pure managed code (no rng, no GameObject member reads) so the offline city-layout
    ///     lab can reach it through <c>BuildStoreLotPlan</c>.
    /// </summary>
    public static class CityStoreLotEntrySelector
    {
        /// <summary>Largest slot/footprint aspect ratio a preferred entry may have.</summary>
        public const float MaxAspectRatio = 1.15f;

        /// <summary>
        ///     Returns the entries whose yawed proxy footprint aspect is within
        ///     <see cref="MaxAspectRatio"/> of the slot's aspect, in the input order.
        ///     When none qualifies (or the slot has no usable aspect) the input is returned
        ///     unchanged, so the caller keeps today's choice as the fallback. Never mutates
        ///     the input and never draws rng, so the caller's draw count is unaffected.
        /// </summary>
        public static List<CityAssembledBuildingCatalogEntry> PreferAspectMatch(
            IReadOnlyList<CityAssembledBuildingCatalogEntry> fitting, Rect slotRect, BlockFace streetFace)
        {
            var preferred = new List<CityAssembledBuildingCatalogEntry>(fitting?.Count ?? 0);
            if (fitting == null || fitting.Count == 0)
                return preferred;

            var slotAspect = Aspect(slotRect.width, slotRect.height);
            if (slotAspect <= 0f)
                return CopyOf(fitting);

            for (var i = 0; i < fitting.Count; i++)
            {
                var entry = fitting[i];
                if (entry == null)
                    continue;
                if (IsAspectWithin(AspectOf(entry, streetFace), slotAspect))
                    preferred.Add(entry);
            }

            return preferred.Count > 0 ? preferred : CopyOf(fitting);
        }

        /// <summary>
        ///     Yawed proxy footprint aspect: world X extent / world Z extent after the
        ///     placement yaw (road-facing yaw + door offset), matching the extents the
        ///     fill-exact scale divides the slot by.
        /// </summary>
        private static float AspectOf(CityAssembledBuildingCatalogEntry entry, BlockFace streetFace)
        {
            // The proxy footprint is the dimension the selector promises to fit; using it
            // keeps the choice independent of whether the real prefab could be measured.
            var useProxy = entry.hasProxyFootprint;
            var width = entry.ResolvePlacementWidth(useProxy);
            var depth = entry.ResolvePlacementDepth(useProxy);
            var doorYaw = entry.doorYawResolved ? entry.doorYawOffsetDegrees : entry.yawOffsetDegrees;
            var yaw = CityBuildingRoadFacingUtility.GetRoadFacingYaw(streetFace) + doorYaw;
            CityBuildingRoadFacingUtility.GetWorldExtents(width, depth, yaw, out var extentX, out var extentZ);
            return Aspect(extentX, extentZ);
        }

        private static bool IsAspectWithin(float footprintAspect, float slotAspect)
        {
            if (footprintAspect <= 0f || slotAspect <= 0f)
                return false;
            var ratio = footprintAspect > slotAspect
                ? footprintAspect / slotAspect
                : slotAspect / footprintAspect;
            return ratio <= MaxAspectRatio;
        }

        private static float Aspect(float width, float depth) => depth > 0.01f ? width / depth : 0f;

        private static List<CityAssembledBuildingCatalogEntry> CopyOf(
            IReadOnlyList<CityAssembledBuildingCatalogEntry> entries)
        {
            var copy = new List<CityAssembledBuildingCatalogEntry>(entries.Count);
            for (var i = 0; i < entries.Count; i++)
                copy.Add(entries[i]);
            return copy;
        }
    }
}
