// StructureStreamResolver.cs
// Scope: pick the RIGHT world-tile stream source and catalog for the building hosts.
//
// WHY THIS EXISTS. World.unity carries two WorldTileStreamSource components: the WorldBuilder's catalog
// (the one that holds and adopts the standing tiles) and a WorldBuilderStack catalog whose tile set stayed
// empty. WorldTileStreamSourceUtility.FindBridge returns whichever comes first in the scene, so the hosts
// could subscribe to a catalog that never emits a transition. The preference below is exactly the brief's:
// a source whose Session.TileSizeMeters is positive (i.e. Configure() ran for the live session wins); ties
// go to a catalog that actually holds tiles. FindBridge itself is untouched.
//
// One-time scene queries only: every entry point is called on enable or on a throttled re-resolve, never
// per frame once a configured source is in hand.
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Building.Streaming
{
    internal static class StructureStreamResolver
    {
        /// <summary>
        ///     The best source for this session. <paramref name="current"/> is kept when it already has a
        ///     configured session, so a resolved subscription is never churned.
        /// </summary>
        public static WorldTileStreamSource FindPreferredSource(WorldTileStreamSource current)
        {
            if (HasConfiguredSession(current))
            {
                return current;
            }

            var sources = Object.FindObjectsByType<WorldTileStreamSource>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            WorldTileStreamSource best = null;
            var bestTileSize = 0f;
            var bestCount = -1;

            for (var i = 0; i < sources.Length; i++)
            {
                var candidate = sources[i];
                if (candidate == null)
                {
                    continue;
                }

                var tileSize = candidate.Session.TileSizeMeters;
                var count = TileCountOf(candidate);

                if (best == null || tileSize > bestTileSize ||
                    (Mathf.Approximately(tileSize, bestTileSize) && count > bestCount))
                {
                    best = candidate;
                    bestTileSize = tileSize;
                    bestCount = count;
                }
            }

            return best != null ? best : WorldTileStreamSourceUtility.FindBridge();
        }

        /// <summary>The preferred source as a concrete catalog, or the first catalog when none is configured.</summary>
        public static WorldTileCatalog FindPreferredCatalog()
        {
            if (FindPreferredSource(null) is WorldTileCatalog preferred)
            {
                return preferred;
            }

            return Object.FindFirstObjectByType<WorldTileCatalog>(FindObjectsInactive.Include);
        }

        /// <summary>True when the source has been configured for a live session.</summary>
        public static bool HasConfiguredSession(WorldTileStreamSource source) =>
            source != null && source.Session.TileSizeMeters > 0f;

        private static int TileCountOf(WorldTileStreamSource source) =>
            source is WorldTileCatalog catalog ? catalog.Count : 0;
    }
}
