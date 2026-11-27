using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Roads
{
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        private const float PartialBedClearance = 0.3f;
        private const float PartialShoulder = 5f;
        private const float PartialFeather = 31f;
        internal Dictionary<int, PolylineHeightProfile> PartialRoadHeightProfiles { get; private set; }

        private Dictionary<int, PolylineHeightProfile> GradePartialCityRoads(
            IReadOnlyList<RoadPolyline> roads, RoadNetworkSettings settings)
        {
            var pads = _infrastructureArtifacts?.CityPads;
            if (!settings.enablePartialCityGrading || !PartialCityGrading.HasPartialPad(pads))
                return null;

            var selected = new List<RoadPolyline>();
            foreach (var road in roads)
            {
                if (road.roadClass != RoadClass.Highway && road.widthMeters > 0f &&
                    road.pointsXZ.Exists(point => PartialCityGrading.Contains(pads, point)))
                    selected.Add(road);
            }

            if (selected.Count == 0) return null;
            // WB-FIX 17 (B2): hold the street bed to the design grade inside a small cut/fill
            // envelope; an over-hard street was already dropped or kept as a lane by the layout.
            var cap = settings.StreetCapOn
                ? new PartialCityRoadProfiles.StreetGradeCap(
                    settings.StreetMaxGradePercent, settings.StreetHardGradePercent)
                : default;
            var maxFill = settings.StreetCapOn
                ? settings.StreetMaxFillMeters
                : float.PositiveInfinity;
            var maxCut = settings.StreetCapOn
                ? settings.StreetMaxCutMeters
                : float.PositiveInfinity;
            var solved = PartialCityRoadProfiles.Solve(selected,
                SampleLayoutGround,
                out _, road => road.roadClass == RoadClass.Local
                    ? settings.maxLocalRoadSlopeDegrees
                    : settings.maxArterialRoadSlopeDegrees,
                null, maxFill, maxCut, cap,
                road => road.isStreetGradeLane
                    ? PartialCityRoadProfiles.StreetLaneHardGradePercent
                    : settings.StreetHardGradePercent);
            var profiles = MakePartialProfiles(solved);
            if (WriteRoadTerrainHeightmaps) WritePartialRoadBeds(selected, profiles);
            return profiles;
        }

        /// <summary>The layout grade pass samples the same landform field the partial beds use.</summary>
        private float SampleLayoutGround(Vector2 point)
        {
            var landforms = _infrastructureArtifacts?.Landforms;
            return landforms?.WorldHeights != null
                ? LandformFieldSampling.SampleBilinear(landforms, point.x, point.y)
                : ResolveGroundHeight(point);
        }

        private static Dictionary<int, PolylineHeightProfile> MakePartialProfiles(
            Dictionary<int, List<Vector3>> solved)
        {
            var profiles = new Dictionary<int, PolylineHeightProfile>(solved.Count);
            foreach (var entry in solved)
            {
                var stations = new List<Vector2>(entry.Value.Count);
                var heights = new float[entry.Value.Count];
                for (var i = 0; i < entry.Value.Count; i++)
                {
                    var station = entry.Value[i];
                    stations.Add(new Vector2(station.x, station.z));
                    heights[i] = station.y;
                }

                var profile = PolylineHeightProfile.FromHeights(stations, heights);
                if (profile != null) profiles.Add(entry.Key, profile);
            }
            return profiles;
        }

        private void WritePartialRoadBeds(
            List<RoadPolyline> roads, Dictionary<int, PolylineHeightProfile> profiles)
        {
            var byTerrain = new Dictionary<Terrain, List<TerrainHeightFlattener.PolylineFlattenRequest>>();
            foreach (var road in roads)
            {
                if (!profiles.TryGetValue(road.id, out var profile)) continue;
                var halfWidth = road.widthMeters * 0.5f + PartialShoulder;
                var bounds = CityRegionSiteLayoutUtility.ExpandRect(profile.BoundsXZ, halfWidth + PartialFeather);
                if (!WorldTileInfoUtility.TryResolveAllTerrainsOverlapping(bounds, out var terrains)) continue;
                var request = new TerrainHeightFlattener.PolylineFlattenRequest(
                    profile, halfWidth, PartialFeather, PartialBedClearance, IsWaterProtected, float.MaxValue);
                foreach (var terrain in terrains)
                {
                    if (!byTerrain.TryGetValue(terrain, out var requests))
                        byTerrain.Add(terrain, requests = new List<TerrainHeightFlattener.PolylineFlattenRequest>());
                    requests.Add(request);
                }
            }

            foreach (var entry in byTerrain)
                TerrainHeightFlattener.FlattenPolylinesBatch(entry.Key, entry.Value);
            if (TryResolveWorldTileCatalog(out var catalog))
                WorldTerrainNeighborUtility.StitchAndLink(catalog);
            CityHubTerrainFlattener.SyncHighwayBedTerrains(byTerrain.Keys);
            InvalidateTerrainSamplerCache();
        }

        internal float SamplePartialRoadHeight(Vector2 point, float fallback, float surfaceLift)
        {
            var profiles = PartialRoadHeightProfiles;
            if (profiles == null) return fallback;
            var distance = 18f;
            var height = fallback;
            foreach (var profile in profiles.Values)
            {
                var bounds = profile.BoundsXZ;
                if (point.x < bounds.xMin - distance || point.x > bounds.xMax + distance ||
                    point.y < bounds.yMin - distance || point.y > bounds.yMax + distance)
                    continue;
                var candidate = profile.QueryNearest(point, distance, out _, out var value, out _);
                if (candidate >= distance) continue;
                distance = candidate;
                height = value - surfaceLift;
            }
            return height;
        }
    }
}
