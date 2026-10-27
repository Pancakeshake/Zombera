using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Resolves the spawn region: the largest city site the player spawns in, padded by the radius.
    ///
    ///     WHY IT IS NOT "THE SPAWN POINT". The spawn point is chosen at RUNTIME by SpawnPointSelector, which
    ///     takes the LARGEST site by area and then scans a grid inside CityExclusionBounds.SitePlateauRect for
    ///     the flattest sample. It cannot be known here. What IS build-time computable is that same plateau
    ///     rect, and the spawn is inside it by construction - measured, the real spawn (9734.10, 31.58,
    ///     7973.00) is exactly that rect's inset corner. So this keeps a RADIUS around the plateau centre,
    ///     widened if necessary to contain the whole plateau.
    ///
    ///     It reads the sites the way the spawner WILL at runtime, not the way they happen to look now. That
    ///     distinction is load-bearing: inside a build domain Artifacts.Sites can hold every city in the scene
    ///     (13 measured), while a fresh runtime domain sees only the persisted CityRegion asset (2 measured).
    ///     Keying on the persisted asset keeps this consistent with what the player gets.
    /// </summary>
    internal static class SpawnRegionKeepRect
    {
        /// <summary>
        ///     The area to keep: a square of side 2r about the largest city site's centre, widened when the
        ///     radius would cut the city itself. Also used by <see cref="SpawnRegionTileActivation"/>, which may
        ///     pass a null context so only the persisted CityRegion asset is read.
        /// </summary>
        internal static bool TryResolve(
            WorldBuildContext context, float radiusMeters, out Rect keep, out string detail)
        {
            keep = default;
            detail = null;

            if (!TryResolveLargestSite(context, out var centre, out var halfW, out var halfD)) { return false; }

            // The spawn is inside the plateau, so a radius smaller than the plateau's half-diagonal would
            // cut away part of the city the player is standing in. Widening is reported rather than silent.
            var needed = Mathf.Sqrt(halfW * halfW + halfD * halfD) + 100f;
            var radius = Mathf.Max(radiusMeters, needed);
            if (radius > radiusMeters)
                detail = "radius widened from " + radiusMeters.ToString("F0") + " to " + radius.ToString("F0");

            keep = Rect.MinMaxRect(centre.x - radius, centre.y - radius,
                                   centre.x + radius, centre.y + radius);
            return true;
        }

        /// <summary>
        ///     The largest city site, read from the persisted region asset first so it matches the runtime
        ///     spawner, falling back to the in-domain site plan only when no region asset exists.
        /// </summary>
        private static bool TryResolveLargestSite(
            WorldBuildContext context, out Vector2 centre, out float halfW, out float halfD)
        {
            centre = default;
            halfW = 0f;
            halfD = 0f;

            var region = CityPrefabRoadNetworkBuilder.FindActiveRegionAsset();
            if (region != null && region.SiteCount > 0)
                return TryPickLargest(region, out centre, out halfW, out halfD);

            var sites = context?.Artifacts?.Sites?.CitySites;
            if (sites == null) { return false; }

            var best = 0f;
            var found = false;
            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                var area = site.HalfWidthMeters * site.HalfDepthMeters;
                if (area <= best) { continue; }
                best = area;
                centre = site.CenterXZ;
                halfW = site.HalfWidthMeters;
                halfD = site.HalfDepthMeters;
                found = true;
            }
            return found;
        }

        private static bool TryPickLargest(
            CityRegionAsset region, out Vector2 centre, out float halfW, out float halfD)
        {
            centre = default;
            halfW = 0f;
            halfD = 0f;

            var best = 0f;
            var found = false;
            for (var i = 0; i < region.SiteCount; i++)
            {
                var site = region.GetSite(i);
                var area = site.halfWidthMeters * site.halfDepthMeters;
                if (area <= best) { continue; }
                best = area;
                centre = site.centerXZ;
                halfW = site.halfWidthMeters;
                halfD = site.halfDepthMeters;
                found = true;
            }
            return found;
        }
    }
}
