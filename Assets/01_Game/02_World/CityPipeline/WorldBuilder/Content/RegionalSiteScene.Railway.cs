using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Installs small track sections independently so the terrain streamer can cull them.
    internal static partial class RegionalSiteScene
    {
        private const string RailSectionPrefix = "Railway_";

        private static IEnumerator InstallRailway(WorldBuildContext context, Transform root, Shader shader,
            HashSet<WorldTileCoord> tiles, IReadOnlyList<RoadPolyline> savedRoads)
        {
            var services = context.Artifacts.RegionalRailServices;
            var terrain = RegionalTrainTerrain.Stamp(context, services, savedRoads);
            while (terrain.MoveNext())
                yield return terrain.Current;
            // P14 R10: rail tunnel mouths
            InstallRailTunnelMouths(context, root);
            var parts = RegionalTrainConstruction.Plan(services);
            for (var i = 0; i < parts.Count; i++)
            {
                context.Cancellation.ThrowIfRequested();
                var part = parts[i];
                if (!IntersectsRailBounds(context.Session, tiles, PartBounds(part.Vertices)))
                    continue;
                var parent = CreateRoot(RailSectionPrefix + part.SiteId.ToString("x16") + "_" + i, root, part.Vertices[0]);
                BuildPart(parent, part, shader, new Dictionary<string, Material>(), context.WorldBuilder);
                yield return null;
            }
        }

        private static bool IsRailSectionInScope(WorldMapSession session, HashSet<WorldTileCoord> tiles, Transform section)
        {
            if (!section.name.StartsWith(RailSectionPrefix, StringComparison.Ordinal))
                return false;
            var renderer = section.GetComponentInChildren<MeshRenderer>(true);
            if (renderer == null)
                return false;
            var bounds = renderer.bounds;
            return IntersectsRailBounds(session, tiles, Rect.MinMaxRect(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z));
        }

        private static Rect PartBounds(IReadOnlyList<Vector3> vertices)
        {
            var min = RegionalTrainLayout.XZ(vertices[0]);
            var max = min;
            foreach (var vertex in vertices)
            {
                var point = RegionalTrainLayout.XZ(vertex);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static bool IntersectsRailBounds(WorldMapSession session, HashSet<WorldTileCoord> tiles, Rect bounds)
        {
            var tileSize = Mathf.Max(1f, session.TileSizeMeters);
            var low = (bounds.min - session.WorldOriginXZ) / tileSize;
            var high = (bounds.max - session.WorldOriginXZ) / tileSize;
            foreach (var tile in tiles)
                if (tile.X >= Mathf.FloorToInt(low.x) && tile.X <= Mathf.FloorToInt(high.x) &&
                    tile.Z >= Mathf.FloorToInt(low.y) && tile.Z <= Mathf.FloorToInt(high.y))
                    return true;
            return false;
        }
    }
}
