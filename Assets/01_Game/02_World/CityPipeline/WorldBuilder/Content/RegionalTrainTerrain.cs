using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Seats the rail bed into dry terrain. Bridge spans remain clear of the height stamp.
    internal static class RegionalTrainTerrain
    {
        private const float BlendMeters = 8f;

        public static IEnumerator Stamp(WorldBuildContext context, IReadOnlyList<RegionalRailService> services,
            IReadOnlyList<RoadPolyline> savedRoads)
        {
            var catalog = context.WorldBuilder?.TileCatalog;
            if (catalog == null || services == null)
                yield break;
            var tiles = new List<Tiles.WorldTileCoord>();
            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, tiles);
            var roads = savedRoads ?? UrbanBusStreetPlan.MergeRoads(context.Artifacts.Roads?.Roads,
                context.Artifacts.CityGeneratedRoads);
            var protection = new RailBedWaterGuard(context.Artifacts.Hydrology, context.WorldBuilder.HydrologyQuery, roads);
            foreach (var service in services)
            {
                if (!service.HasPhysicalVehicle)
                    continue;
                var routine = StampService(context, catalog, tiles, service, protection);
                while (routine.MoveNext())
                    yield return null;
            }
        }

        private static IEnumerator StampService(WorldBuildContext context, Tiles.WorldTileCatalog catalog,
            List<Tiles.WorldTileCoord> tiles, RegionalRailService service, RailBedWaterGuard guard)
        {
            var track = BuildRailBed(service);
            var tunnelMask = RegionalRailTunnelMask.Build(service.TrackCenterline, service.Tunnels, service.Id);
            var start = BuildProfile(service.FromAccess.ApproachPath);
            var end = BuildProfile(service.ToAccess.ApproachPath);
            var startDeck = BuildPlatformBed(service.FromAccess);
            var endDeck = BuildPlatformBed(service.ToAccess);
            foreach (var coord in tiles)
            {
                context.Cancellation.ThrowIfRequested();
                if (!catalog.TryGetTile(coord, out var tile) || tile.Terrain == null)
                    continue;
                var terrain = tile.Terrain;
                var halfWidth = HalfWidth(terrain);
                if (!Overlaps(track.BoundsXZ, tile.WorldRectXZ, halfWidth))
                    continue;
                StampTile(terrain, track, guard, halfWidth, RegionalTrainLayout.BedBelowRailMeters, tunnelMask);
                StampStationSurface(terrain, tile.WorldRectXZ, start, guard, halfWidth);
                StampStationSurface(terrain, tile.WorldRectXZ, end, guard, halfWidth);
                StampStationSurface(terrain, tile.WorldRectXZ, startDeck, guard, halfWidth);
                StampStationSurface(terrain, tile.WorldRectXZ, endDeck, guard, halfWidth);
                yield return null;
            }
        }

        private static void StampStationSurface(Terrain terrain, Rect tile, PolylineHeightProfile profile,
            RailBedWaterGuard guard, float halfWidth)
        {
            if (Overlaps(profile.BoundsXZ, tile, halfWidth))
                StampTile(terrain, profile, guard, halfWidth, 0.10f);
        }

        public static PolylineHeightProfile BuildRailBed(RegionalRailService line)
            => BuildProfile(RegionalTrainLayout.WithTrackTails(line));

        private static PolylineHeightProfile BuildPlatformBed(RegionalRailAccess access)
        {
            var outline = RegionalTrainLayout.PlatformOutline(access);
            var height = access.BoardingPosition.y;
            return PolylineHeightProfile.FromHeights(
                new[] { (outline[0] + outline[3]) * 0.5f, (outline[1] + outline[2]) * 0.5f },
                new[] { height, height });
        }

        private static PolylineHeightProfile BuildProfile(IReadOnlyList<Vector3> path)
        {
            var xz = new Vector2[path.Count];
            var y = new float[path.Count];
            for (var i = 0; i < path.Count; i++)
            {
                xz[i] = RegionalTrainLayout.XZ(path[i]);
                y[i] = path[i].y;
            }
            return PolylineHeightProfile.FromHeights(xz, y);
        }

        private static void StampTile(Terrain terrain, PolylineHeightProfile profile, RailBedWaterGuard guard,
            float halfWidth, float clearance, RegionalRailTunnelMask tunnelMask = null)
        {
            bool Excluded(Vector2 point)
            {
                if (tunnelMask != null && tunnelMask.Skip(point, halfWidth + BlendMeters))
                    return true;
                if (guard.Skip(point))
                    return true;
                var bed = profile.SampleHeightAlongPath(point);
                var p = new Vector3(point.x, 0f, point.y);
                var ground = terrain.SampleHeight(p) + terrain.transform.position.y;
                return ground <= bed - clearance;
            }

            var options = new PolylineFlattenOptions(bedClearanceMeters: clearance, skipSample: Excluded);
            TerrainHeightFlattener.FlattenPolyline(terrain, profile, halfWidth, BlendMeters, options);
        }

        private static float HalfWidth(Terrain terrain)
        {
            var grid = terrain.terrainData.heightmapScale;
            return Mathf.Max(RegionalTrainLayout.CutHalfWidthMeters, Mathf.Max(grid.x, grid.z) * 1.5f);
        }

        private static bool Overlaps(Rect rail, Rect tile, float halfWidth)
        {
            var margin = BlendMeters + halfWidth;
            return rail.xMin - margin <= tile.xMax && rail.xMax + margin >= tile.xMin &&
                rail.yMin - margin <= tile.yMax && rail.yMax + margin >= tile.yMin;
        }

        private sealed class RailBedWaterGuard
        {
            private readonly HydrologyPlan _water;
            private readonly IWorldHydrologyQuery _query;
            private readonly List<(RoadPolyline Road, Rect Bounds)> _roads = new();

            public RailBedWaterGuard(HydrologyPlan water, IWorldHydrologyQuery query = null, IReadOnlyList<RoadPolyline> roads = null)
            {
                _water = water;
                _query = query;
                if (roads != null)
                    foreach (var road in roads)
                        if (road?.pointsXZ is { Count: >= 2 })
                            _roads.Add((road, road.BoundsXZ));
            }

            public bool Skip(Vector2 point)
            {
                return IsWater(point) || IsRoad(point);
            }

            private bool IsWater(Vector2 point)
            {
                if (_water != null)
                    return !RegionalTrainLayout.IsDryTrackPoint(_water, point);
                return _query != null && _query.TrySampleWater(point, out var sample) &&
                    (sample.Class != WorldWaterClass.None || sample.DepthMeters > 0f);
            }

            private bool IsRoad(Vector2 point)
            {
                foreach (var (road, bounds) in _roads)
                    if (NearRoad(point, road, bounds))
                        return true;
                return false;
            }

            private static bool NearRoad(Vector2 point, RoadPolyline road, Rect bounds)
            {
                var reach = road.widthMeters * 0.5f + 1f;
                if (point.x < bounds.xMin - reach || point.x > bounds.xMax + reach ||
                    point.y < bounds.yMin - reach || point.y > bounds.yMax + reach)
                    return false;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var a = road.pointsXZ[i - 1];
                    var run = road.pointsXZ[i] - a;
                    var t = Mathf.Clamp01(Vector2.Dot(point - a, run) / Mathf.Max(0.001f, run.sqrMagnitude));
                    if ((point - a - run * t).sqrMagnitude < reach * reach)
                        return true;
                }
                return false;
            }
        }
    }
}
