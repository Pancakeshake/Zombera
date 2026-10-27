using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Switches the FULL world down to the spawn region through <see cref="WorldTileContentIndex"/>, and
    ///     back. Nothing is deleted. This is a measurement lever, not a mode: it reproduces the active set a
    ///     distance-driven tile streamer would leave around the spawn city, so the cost of the inactive rest of
    ///     the world (load, Scene View, frame time) can be A/B'd against the all-active world on one build.
    ///
    ///     The keep rect is resolved exactly as <see cref="QuickplayTrimUtility"/> resolves it, so the region is
    ///     the same city the runtime spawner picks.
    /// </summary>
    public static class SpawnRegionTileActivation
    {
        /// <summary>A tile of terrain margin beyond the content region, so the ground does not end at its edge.</summary>
        private const float TerrainMarginMeters = 1000f;

        /// <summary>
        ///     Deactivates every content tile outside the spawn region and every terrain tile outside it plus a
        ///     margin. A null context reads only the persisted CityRegion asset (outside a build domain).
        /// </summary>
        public static string DeactivateOutsideKeep(
            Transform builderRoot, WorldBuildContext context, float keepRadiusMeters)
        {
            if (builderRoot == null)
                return "Skipped (no city builder)";

            if (!QuickplayTrimUtility.TryResolveKeepRect(context, keepRadiusMeters, out var keep, out _))
                return "Skipped (no city site to keep)";

            var index = EnsureIndex(builderRoot, out var grouping);
            if (index == null)
                return "Skipped (no tile index)";

            var sb = new StringBuilder();
            sb.Append("keep=").Append(Format(keep));
            if (!string.IsNullOrEmpty(grouping)) { sb.Append(' ').Append(grouping); }
            sb.Append(' ').Append(index.ApplyKeepRect(keep, TerrainMarginMeters));
            return sb.ToString();
        }

        /// <summary>Reactivates every indexed member, restoring the full world.</summary>
        public static string ReactivateAll(Transform builderRoot)
        {
            var index = builderRoot != null ? builderRoot.GetComponent<WorldTileContentIndex>() : null;
            return index != null ? index.ActivateAll() : "no tile index";
        }

        /// <summary>
        ///     The index already on the builder root, or one built by the grouping pass. An index with no members
        ///     is treated as missing; grouping is idempotent, so re-running it is the documented recovery.
        /// </summary>
        private static WorldTileContentIndex EnsureIndex(Transform builderRoot, out string grouping)
        {
            grouping = null;

            var index = builderRoot.GetComponent<WorldTileContentIndex>();
            if (index != null && index.MemberCount > 0)
                return index;

            grouping = WorldTileContentGrouping.Build(builderRoot, out index);
            return index;
        }

        private static string Format(Rect r) =>
            "(" + r.xMin.ToString("F0") + "," + r.yMin.ToString("F0") + ")-(" +
            r.xMax.ToString("F0") + "," + r.yMax.ToString("F0") + ")";
    }
}
