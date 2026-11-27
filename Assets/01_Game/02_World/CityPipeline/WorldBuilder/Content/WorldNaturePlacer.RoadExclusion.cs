using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Road corridor exclusion for wilderness nature placement.
    /// </summary>
    /// <remarks>
    ///     WHY A MASK AND NOT A LOOP OVER ROADS. The road gate runs once per candidate position, and a full
    ///     density pass samples the world hundreds of thousands of times (measured: 58,320 instances x up to
    ///     12 attempts). Testing every polyline segment per sample would be O(samples x segments), which is
    ///     tens of billions of distance tests. So the corridors are rasterised ONCE into a coarse bool grid
    ///     and each sample becomes a single array lookup.
    ///
    ///     WHY THE ARTIFACTS. Stage 32 (PlaceWildernessNature) runs long after BuildEasyRoadsMeshes (17), and
    ///     WorldBuildArtifacts already carries both the inter-city network (Roads) and the generated city
    ///     streets (CityGeneratedRoads). Nothing consumed them for nature before this, so trees could stand in
    ///     the middle of a highway.
    /// </remarks>
    public sealed partial class WorldNaturePlacer
    {
        /// <summary>Mask resolution. Roads are tens of metres wide, so 32 m cells are plenty.</summary>
        private const float RoadExclusionCellSize = 32f;

        /// <summary>
        ///     Clearance kept either side of the road surface, on top of the road's own half-width. Tree
        ///     canopies overhang, so this is wider than the verge.
        /// </summary>
        private const float RoadClearanceMeters = 8f;

        private bool[] _roadExclusionMask;
        private Rect _roadMaskRect;
        private int _roadMaskWidth;
        private int _roadMaskHeight;
        private int _roadMaskCells;
        private int _roadMaskSegments;

        /// <summary>Cells marked as road corridor, for the placement log.</summary>
        private int RoadMaskCells => _roadMaskCells;

        /// <summary>Road segments rasterised, for the placement log.</summary>
        private int RoadMaskSegments => _roadMaskSegments;

        private void BuildRoadExclusionMask(Rect bounds, WorldBuildArtifacts artifacts)
        {
            _roadExclusionMask = null;
            _roadMaskCells = 0;
            _roadMaskSegments = 0;
            _roadMaskRect = bounds;

            if (bounds.width <= 0f || bounds.height <= 0f)
                return;

            _roadMaskWidth = Mathf.Max(1, Mathf.CeilToInt(bounds.width / RoadExclusionCellSize));
            _roadMaskHeight = Mathf.Max(1, Mathf.CeilToInt(bounds.height / RoadExclusionCellSize));
            var mask = new bool[_roadMaskWidth * _roadMaskHeight];

            var interCity = artifacts?.Roads?.Roads;
            StampRoadList(mask, interCity);
            StampRoadList(mask, artifacts?.CityGeneratedRoads);
            StampRegionalSites(mask, artifacts?.RegionalSites);
            StampRailAccess(mask, artifacts?.RegionalRailServices);

            _roadExclusionMask = mask;
        }

        private void StampRailAccess(bool[] mask, IReadOnlyList<RegionalRailService> services)
        {
            if (services == null)
                return;
            foreach (var line in services)
            {
                if (!line.HasPhysicalVehicle)
                    continue;
                StampSiteAccess(mask, line.TrackPath);
                StampSiteOutline(mask, RegionalTrainLayout.PlatformOutline(line.FromAccess));
                StampSiteOutline(mask, RegionalTrainLayout.PlatformOutline(line.ToAccess));
                StampSiteAccess(mask, line.FromAccess.PointsXZ);
                StampSiteAccess(mask, line.ToAccess.PointsXZ);
            }
        }

        private void StampRegionalSites(bool[] mask, IReadOnlyList<RegionalSite> sites)
        {
            if (sites == null)
                return;
            foreach (var site in sites)
            {
                StampSiteOutline(mask, site.Outline);
                if (site.Kind == RegionalSiteKind.FerryLanding)
                    foreach (var part in site.Parts)
                        if (part.Kind is "FerryParking" or "FerryShelter")
                            StampSiteOutline(mask, part.Outline);

                foreach (var access in site.Access)
                    StampSiteAccess(mask, access.PointsXZ);
            }
        }

        private void StampSiteOutline(bool[] mask, IReadOnlyList<Vector2> outline)
        {
            var min = outline[0];
            var max = min;
            foreach (var point in outline)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            StampSiteBounds(mask, min, max);
        }
        private void StampSiteBounds(bool[] mask, Vector2 min, Vector2 max)
        {
            var x0 = WorldToMaskX(min.x - RoadClearanceMeters);
            var x1 = WorldToMaskX(max.x + RoadClearanceMeters);
            var z0 = WorldToMaskZ(min.y - RoadClearanceMeters);
            var z1 = WorldToMaskZ(max.y + RoadClearanceMeters);
            if (max.x < _roadMaskRect.xMin || min.x > _roadMaskRect.xMax ||
                max.y < _roadMaskRect.yMin || min.y > _roadMaskRect.yMax)
                return;
            for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var index = z * _roadMaskWidth + x;
                    if (mask[index])
                        continue;
                    mask[index] = true;
                    _roadMaskCells++;
                }
        }

        private void StampSiteAccess(bool[] mask, IReadOnlyList<Vector2> points)
        {
            var clearance = RoadExclusionCellSize * 0.71f + 3f;
            for (var i = 1; i < points.Count; i++)
                StampSegment(mask, points[i - 1], points[i], clearance);
        }

        private void StampRoadList(bool[] mask, IReadOnlyList<RoadPolyline> roads)
        {
            if (roads == null)
                return;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                // Wide roads clear further out, so the corridor follows the actual surface width.
                var clearance = Mathf.Max(RoadClearanceMeters, road.widthMeters * 0.5f + RoadClearanceMeters);
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    StampSegment(mask, road.pointsXZ[i - 1], road.pointsXZ[i], clearance);
                    _roadMaskSegments++;
                }
            }
        }

        /// <summary>
        ///     Marks every cell whose centre lies within <paramref name="clearance"/> of the segment. Tests the
        ///     segment's own expanded AABB rather than walking the segment, so a long straight run costs only
        ///     the cells it actually spans.
        /// </summary>
        private void StampSegment(bool[] mask, Vector2 a, Vector2 b, float clearance)
        {
            var minX = Mathf.Min(a.x, b.x) - clearance;
            var maxX = Mathf.Max(a.x, b.x) + clearance;
            var minZ = Mathf.Min(a.y, b.y) - clearance;
            var maxZ = Mathf.Max(a.y, b.y) + clearance;

            var cx0 = WorldToMaskX(minX);
            var cx1 = WorldToMaskX(maxX);
            var cz0 = WorldToMaskZ(minZ);
            var cz1 = WorldToMaskZ(maxZ);
            var clearanceSq = clearance * clearance;

            for (var cz = cz0; cz <= cz1; cz++)
            {
                for (var cx = cx0; cx <= cx1; cx++)
                {
                    var index = cz * _roadMaskWidth + cx;
                    if (mask[index])
                        continue;

                    var centre = MaskCellCentre(cx, cz);
                    if (DistancePointSegmentSq(centre, a, b) > clearanceSq)
                        continue;

                    mask[index] = true;
                    _roadMaskCells++;
                }
            }
        }

        private bool IsRoadExcluded(Vector2 xz)
        {
            if (_roadExclusionMask == null)
                return false;

            var cx = WorldToMaskX(xz.x);
            var cz = WorldToMaskZ(xz.y);
            return _roadExclusionMask[cz * _roadMaskWidth + cx];
        }

        private int WorldToMaskX(float worldX) => Mathf.Clamp(
            Mathf.FloorToInt((worldX - _roadMaskRect.xMin) / RoadExclusionCellSize), 0, _roadMaskWidth - 1);

        private int WorldToMaskZ(float worldZ) => Mathf.Clamp(
            Mathf.FloorToInt((worldZ - _roadMaskRect.yMin) / RoadExclusionCellSize), 0, _roadMaskHeight - 1);

        private Vector2 MaskCellCentre(int cx, int cz) => new(
            _roadMaskRect.xMin + (cx + 0.5f) * RoadExclusionCellSize,
            _roadMaskRect.yMin + (cz + 0.5f) * RoadExclusionCellSize);

        private static float DistancePointSegmentSq(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq <= 0.0001f)
                return (point - a).sqrMagnitude;

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return (point - (a + t * ab)).sqrMagnitude;
        }
    }
}
