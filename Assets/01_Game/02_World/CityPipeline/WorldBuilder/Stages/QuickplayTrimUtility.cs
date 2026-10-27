using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Keeps one city and deletes everything outside it. Split out of the stage so the stage stays a
    ///     thin delegate and this can be reasoned about (and tested) on its own.
    ///
    ///     WHICH CITY IS KEPT, AND WHY IT IS NOT "THE SPAWN POINT". The spawn point is chosen at RUNTIME by
    ///     SpawnPointSelector, which takes the LARGEST site by area and then scans a grid inside
    ///     CityExclusionBounds.SitePlateauRect for the flattest sample. It cannot be known here. What IS
    ///     build-time computable is that same plateau rect, and the spawn is inside it by construction -
    ///     measured, the real spawn (9734.10, 31.58, 7973.00) is exactly that rect's inset corner. So this
    ///     keeps a RADIUS around the plateau centre, widened if necessary to contain the whole plateau.
    ///
    ///     It reads the sites the way the spawner WILL at runtime, not the way they happen to look now. That
    ///     distinction is load-bearing: inside a build domain Artifacts.Sites can hold every city in the
    ///     scene (13 measured), while a fresh runtime domain sees only the persisted CityRegion asset
    ///     (2 measured). Keying on the persisted asset keeps this consistent with what the player gets.
    /// </summary>
    internal static class QuickplayTrimUtility
    {
        private const float TileSizeMeters = 1000f;

        /// <summary>A tile of margin beyond the keep area, so the ground does not end at the city edge.</summary>
        private const float TerrainMarginMeters = 1000f;

        public static string Trim(WorldBuildContext context, float keepRadiusMeters)
        {
            if (!TryResolveKeepRect(context, keepRadiusMeters, out var keep, out var note))
                return "Skipped (no city site to keep)";

            var sb = new StringBuilder();
            sb.Append("keep=").Append(Format(keep));
            if (!string.IsNullOrEmpty(note)) { sb.Append(" (").Append(note).Append(')'); }

            TrimCityAreas(context, keep, sb);
            TrimRoadNetwork(context, keep, sb);
            TrimTerrainTiles(context, keep, sb);
            return sb.ToString();
        }

        /// <summary>
        ///     The area to keep: a square of side 2r about the largest city site's centre, widened when the
        ///     radius would cut the city itself. Also used by <see cref="SpawnRegionTileActivation"/>, which may
        ///     pass a null context so only the persisted CityRegion asset is read.
        /// </summary>
        internal static bool TryResolveKeepRect(
            WorldBuildContext context, float radiusMeters, out Rect keep, out string note)
        {
            keep = default;
            note = null;

            if (!TryResolveLargestSite(context, out var centre, out var halfW, out var halfD)) { return false; }

            // The spawn is inside the plateau, so a radius smaller than the plateau's half-diagonal would
            // trim away part of the city the player is standing in. Widening is reported rather than silent.
            var needed = Mathf.Sqrt(halfW * halfW + halfD * halfD) + 100f;
            var radius = Mathf.Max(radiusMeters, needed);
            if (radius > radiusMeters)
                note = "radius widened from " + radiusMeters.ToString("F0") + " to " + radius.ToString("F0");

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

        /// <summary>
        ///     Deletes whole city blocks outside the keep area. A block is kept when its bounds INTERSECT -
        ///     not when they are contained - so the city edge is not cut in half.
        /// </summary>
        private static void TrimCityAreas(WorldBuildContext context, Rect keep, StringBuilder sb)
        {
            var root = context.CityBuilder != null
                ? context.CityBuilder.transform.Find(CityPrefabRoadNetworkBuilder.AreasContainerName)
                : null;
            if (root == null) { sb.Append(" areas=none"); return; }

            var doomed = new List<GameObject>();
            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (!TryWorldBoundsXZ(child.gameObject, out var bounds)) { continue; }
                if (!bounds.Overlaps(keep)) { doomed.Add(child.gameObject); }
            }

            for (var i = 0; i < doomed.Count; i++) { Destroy(doomed[i]); }
            sb.Append(" areasRemoved=").Append(doomed.Count).Append('/').Append(root.childCount);
        }

        /// <summary>
        ///     Deletes individual props outside the keep area. These hang FLAT under their containers rather
        ///     than nested per city, so every one needs its own world-XZ test.
        /// </summary>
        private static void TrimRoadNetwork(WorldBuildContext context, Rect keep, StringBuilder sb)
        {
            var builder = context.CityBuilder;
            var root = builder != null ? builder.transform.Find("ProceduralRoadNetwork") : null;
            if (root == null) { sb.Append(" props=none"); return; }

            var removed = 0;
            var seen = 0;
            for (var c = 0; c < root.childCount; c++)
            {
                var container = root.GetChild(c);
                var doomed = new List<GameObject>();
                for (var i = 0; i < container.childCount; i++)
                {
                    var child = container.GetChild(i);
                    seen++;
                    if (!TryWorldBoundsXZ(child.gameObject, out var bounds)) { continue; }
                    if (!bounds.Overlaps(keep)) { doomed.Add(child.gameObject); }
                }
                for (var i = 0; i < doomed.Count; i++) { Destroy(doomed[i]); }
                removed += doomed.Count;
            }

            sb.Append(" propsRemoved=").Append(removed).Append('/').Append(seen);
        }

        /// <summary>
        ///     Destroys terrain tiles whose 1 km square lies wholly outside the keep area plus a margin.
        ///     This is the largest single load-time win - 144 terrains resident becomes a handful.
        /// </summary>
        private static void TrimTerrainTiles(WorldBuildContext context, Rect keep, StringBuilder sb)
        {
            var builder = context.CityBuilder;
            var grid = builder != null ? builder.transform.Find("WorldTerrainGrid") : null;
            if (grid == null) { sb.Append(" terrain=none"); return; }

            var padded = Rect.MinMaxRect(
                keep.xMin - TerrainMarginMeters, keep.yMin - TerrainMarginMeters,
                keep.xMax + TerrainMarginMeters, keep.yMax + TerrainMarginMeters);

            var doomed = new List<GameObject>();
            for (var i = 0; i < grid.childCount; i++)
            {
                var tile = grid.GetChild(i);
                var p = tile.position;
                var rect = Rect.MinMaxRect(p.x, p.z, p.x + TileSizeMeters, p.z + TileSizeMeters);
                if (!rect.Overlaps(padded)) { doomed.Add(tile.gameObject); }
            }

            for (var i = 0; i < doomed.Count; i++) { Destroy(doomed[i]); }
            sb.Append(" terrainRemoved=").Append(doomed.Count).Append('/').Append(grid.childCount);

            // The catalog holds references to the terrains just destroyed; without this it keeps handing out
            // dead tiles to every later system that asks it what exists.
            context.WorldBuilder?.TileCatalog?.SanitizeDestroyedTerrains();
        }

        /// <summary>World-space XZ bounds of everything drawn under a GameObject, or false when it draws nothing.</summary>
        private static bool TryWorldBoundsXZ(GameObject go, out Rect bounds)
        {
            bounds = default;
            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) { return false; }

            var b = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) { b.Encapsulate(renderers[i].bounds); }

            var min = b.min;
            var max = b.max;
            bounds = Rect.MinMaxRect(min.x, min.z, max.x, max.z);
            return true;
        }

        /// <summary>
        ///     Edit-safe delete. DestroyImmediate in the editor because Destroy is deferred to the end of the
        ///     frame, and the next stage would see the objects still present.
        /// </summary>
        private static void Destroy(Object target)
        {
            if (target == null) { return; }
#if UNITY_EDITOR
            if (!Application.isPlaying) { Object.DestroyImmediate(target); return; }
#endif
            Object.Destroy(target);
        }

        private static string Format(Rect r) =>
            "(" + r.xMin.ToString("F0") + "," + r.yMin.ToString("F0") + ")-(" +
            r.xMax.ToString("F0") + "," + r.yMax.ToString("F0") + ")";
    }
}
