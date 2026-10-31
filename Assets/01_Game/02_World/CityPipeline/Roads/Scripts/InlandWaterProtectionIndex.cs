using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Uniform-grid lookup for the road-stack inland-water bed guard. It answers the same question as
    ///     <c>CityPrefabRoadNetworkBuilder.TryResolveProtectedSurface</c> - "which water footprint, if any,
    ///     owns this world XZ, and at what surface height" - without walking every segment of every feature
    ///     for every heightmap cell.
    /// </summary>
    /// <remarks>
    ///     WHY IT IS EXACT, NOT APPROXIMATE. An entry (one feature point, or one segment including the
    ///     closing segment of a closed feature) is inserted into every grid cell its expanded AABB touches:
    ///     the AABB of the point/segment grown by the largest radius the entry can ever test. The footprint
    ///     the original accepts (<c>distanceSq &lt;= radius * radius</c>) is a subset of that AABB, so a cell
    ///     the AABB misses cannot contain a point the entry would accept - the entry may be skipped for the
    ///     whole cell. Entries are appended in the original iteration order (feature order, then point or
    ///     segment order, closing segment last), so the per-cell replay keeps the original strict
    ///     <c>distanceSq &gt;= closestDistanceSq</c> tie-break. The per-entry arithmetic is copied verbatim
    ///     from the builder, so the returned <c>bool</c> and surface Y are bit-identical.
    ///     <para>
    ///     FINITE QUERY COORDINATES ONLY. The original's NaN comparisons silently accept the last candidate;
    ///     heightmap cells and every production caller pass finite XZ, so the index does not reproduce that
    ///     undefined case.
    ///     </para>
    /// </remarks>
    internal sealed class InlandWaterProtectionIndex
    {
        /// <summary>Grown by this much past the maximum radius so float rounding at a cell edge cannot lose a hit.</summary>
        private const float SafetyMarginMeters = 1e-3f;

        /// <summary>Cell size chosen by measurement on the road-finish seeds (16/32/64 m were compared).</summary>
        internal const float DefaultCellSizeMeters = 16f;

        /// <summary>A reused-grid budget; a plan that needs more falls back to the original linear walk.</summary>
        private const long MaxCells = 4L * 1024L * 1024L;

        private readonly struct Entry
        {
            public readonly InlandWaterFootprintPlan.Point From;
            /// <summary>Null for a single-point feature, otherwise the segment's second control.</summary>
            public readonly InlandWaterFootprintPlan.Point To;

            public Entry(InlandWaterFootprintPlan.Point from, InlandWaterFootprintPlan.Point to)
            {
                From = from;
                To = to;
            }
        }

        private readonly struct Box
        {
            public readonly Entry Entry;
            public readonly float MinX;
            public readonly float MinZ;
            public readonly float MaxX;
            public readonly float MaxZ;

            public Box(Entry entry, float minX, float minZ, float maxX, float maxZ)
            {
                Entry = entry;
                MinX = minX;
                MinZ = minZ;
                MaxX = maxX;
                MaxZ = maxZ;
            }
        }

        private readonly List<Entry>[] _cells;
        private readonly int _width;
        private readonly int _height;
        private readonly float _originX;
        private readonly float _originZ;
        private readonly float _cellSize;

        /// <summary>False when the plan carries a non-finite coordinate or radius (or an absurd extent).</summary>
        internal bool IsUsable { get; }

        /// <summary>Entries visited by <see cref="TryResolve"/>; a probe for the road-finish harness only.</summary>
        internal long ProbeEntryTests { get; private set; }

        internal InlandWaterProtectionIndex(InlandWaterFootprintPlan plan)
            : this(plan, DefaultCellSizeMeters)
        {
        }

        internal InlandWaterProtectionIndex(InlandWaterFootprintPlan plan, float cellSizeMeters)
        {
            _cellSize = Mathf.Max(1f, cellSizeMeters);
            var features = plan?.Features;
            if (features == null)
            {
                IsUsable = false;
                return;
            }

            var boxes = new List<Box>(Entries(features));
            if (!CollectBoxes(features, boxes))
            {
                IsUsable = false;
                return;
            }

            if (boxes.Count == 0)
            {
                _cells = new List<Entry>[0];
                IsUsable = true;
                return;
            }

            if (!TryResolveGrid(boxes, out _originX, out _originZ, out _width, out _height))
            {
                IsUsable = false;
                return;
            }

            _cells = new List<Entry>[_width * _height];
            for (var i = 0; i < boxes.Count; i++)
                Insert(boxes[i]);
            IsUsable = true;
        }

        /// <summary>
        ///     Replays the builder's protected-surface resolution over the entries that can contain the query.
        /// </summary>
        internal bool TryResolve(Vector2 worldXZ, out float surfaceWorldY)
        {
            surfaceWorldY = 0f;
            var cells = _cells;
            if (cells == null || cells.Length == 0)
                return false;

            var cellX = Mathf.FloorToInt((worldXZ.x - _originX) / _cellSize);
            var cellZ = Mathf.FloorToInt((worldXZ.y - _originZ) / _cellSize);
            if (cellX < 0 || cellZ < 0 || cellX >= _width || cellZ >= _height)
                return false;

            var list = cells[cellZ * _width + cellX];
            if (list == null)
                return false;

            var found = false;
            var closestDistanceSq = float.PositiveInfinity;
            for (var i = 0; i < list.Count; i++)
            {
#if GUARD_INDEX_PROBE
                ProbeEntryTests++;
#endif
                var entry = list[i];
                if (entry.To == null)
                    ResolvePointSurface(entry.From, worldXZ, ref found, ref closestDistanceSq, ref surfaceWorldY);
                else
                    ResolveSegmentSurface(entry.From, entry.To, worldXZ,
                        ref found, ref closestDistanceSq, ref surfaceWorldY);
            }

            return found;
        }

        /// <summary>Upper bound on inserted entries, used only as the list capacity hint.</summary>
        private static int Entries(IReadOnlyList<InlandWaterFootprintPlan.Feature> features)
        {
            var count = 0;
            for (var i = 0; i < features.Count; i++)
            {
                var points = features[i]?.Points;
                if (points == null || points.Count == 0)
                    continue;
                count += points.Count == 1 ? 1 : points.Count - 1 + (features[i].Closed ? 1 : 0);
            }

            return count;
        }

        private static bool CollectBoxes(IReadOnlyList<InlandWaterFootprintPlan.Feature> features, List<Box> boxes)
        {
            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                var points = feature?.Points;
                if (points == null || points.Count == 0)
                    continue;
                if (points.Count == 1)
                {
                    if (!TryAddPoint(points[0], boxes))
                        return false;
                    continue;
                }

                for (var i = 0; i < points.Count - 1; i++)
                    if (!TryAddSegment(points[i], points[i + 1], boxes))
                        return false;
                if (feature.Closed && !TryAddSegment(points[points.Count - 1], points[0], boxes))
                    return false;
            }

            return true;
        }

        private static bool TryAddPoint(InlandWaterFootprintPlan.Point point, List<Box> boxes)
        {
            if (point == null)
                return true;
            if (!IsFinite(point.CenterXZ) || !IsFinite(point.TargetWetHalfWidthMeters))
                return false;

            var radius = Mathf.Max(0f, point.TargetWetHalfWidthMeters) + SafetyMarginMeters;
            boxes.Add(new Box(new Entry(point, null),
                point.CenterXZ.x - radius, point.CenterXZ.y - radius,
                point.CenterXZ.x + radius, point.CenterXZ.y + radius));
            return true;
        }

        private static bool TryAddSegment(
            InlandWaterFootprintPlan.Point from,
            InlandWaterFootprintPlan.Point to,
            List<Box> boxes)
        {
            if (from == null || to == null)
                return true;
            if (!IsFinite(from.CenterXZ) || !IsFinite(to.CenterXZ) ||
                !IsFinite(from.TargetWetHalfWidthMeters) || !IsFinite(to.TargetWetHalfWidthMeters))
                return false;

            // The original interpolates the RAW widths, so a negative width still rejects at |width|.
            var radius = Mathf.Max(Mathf.Abs(from.TargetWetHalfWidthMeters),
                             Mathf.Abs(to.TargetWetHalfWidthMeters)) + SafetyMarginMeters;
            boxes.Add(new Box(new Entry(from, to),
                Mathf.Min(from.CenterXZ.x, to.CenterXZ.x) - radius,
                Mathf.Min(from.CenterXZ.y, to.CenterXZ.y) - radius,
                Mathf.Max(from.CenterXZ.x, to.CenterXZ.x) + radius,
                Mathf.Max(from.CenterXZ.y, to.CenterXZ.y) + radius));
            return true;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool IsFinite(Vector2 value) => IsFinite(value.x) && IsFinite(value.y);

        private bool TryResolveGrid(List<Box> boxes, out float originX, out float originZ,
            out int width, out int height)
        {
            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            for (var i = 0; i < boxes.Count; i++)
            {
                minX = Mathf.Min(minX, boxes[i].MinX);
                minZ = Mathf.Min(minZ, boxes[i].MinZ);
                maxX = Mathf.Max(maxX, boxes[i].MaxX);
                maxZ = Mathf.Max(maxZ, boxes[i].MaxZ);
            }

            originX = Mathf.Floor(minX / _cellSize) * _cellSize;
            originZ = Mathf.Floor(minZ / _cellSize) * _cellSize;
            var cellsX = (long)Mathf.Floor(((maxX - originX) / _cellSize)) + 1L;
            var cellsZ = (long)Mathf.Floor(((maxZ - originZ) / _cellSize)) + 1L;
            if (cellsX <= 0L || cellsZ <= 0L || cellsX > MaxCells || cellsZ > MaxCells ||
                cellsX * cellsZ > MaxCells)
            {
                width = 0;
                height = 0;
                return false;
            }

            width = (int)cellsX;
            height = (int)cellsZ;
            return true;
        }

        private void Insert(in Box box)
        {
            var firstX = CellX(box.MinX);
            var lastX = CellX(box.MaxX);
            var firstZ = CellZ(box.MinZ);
            var lastZ = CellZ(box.MaxZ);
            for (var z = firstZ; z <= lastZ; z++)
            for (var x = firstX; x <= lastX; x++)
            {
                var index = z * _width + x;
                var list = _cells[index];
                if (list == null)
                {
                    list = new List<Entry>(2);
                    _cells[index] = list;
                }

                list.Add(box.Entry);
            }
        }

        private int CellX(float worldX) => Mathf.Clamp(Mathf.FloorToInt((worldX - _originX) / _cellSize), 0, _width - 1);

        private int CellZ(float worldZ) => Mathf.Clamp(Mathf.FloorToInt((worldZ - _originZ) / _cellSize), 0, _height - 1);

        // ---- Verbatim copies of CityPrefabRoadNetworkBuilder's per-entry arithmetic. -------------------

        private static void ResolvePointSurface(
            InlandWaterFootprintPlan.Point point,
            Vector2 worldXZ,
            ref bool found,
            ref float closestDistanceSq,
            ref float surfaceWorldY)
        {
            var distanceSq = (worldXZ - point.CenterXZ).sqrMagnitude;
            var radius = Mathf.Max(0f, point.TargetWetHalfWidthMeters);
            if (distanceSq > radius * radius || distanceSq >= closestDistanceSq)
                return;
            found = true;
            closestDistanceSq = distanceSq;
            surfaceWorldY = point.SurfaceWorldY;
        }

        private static void ResolveSegmentSurface(
            InlandWaterFootprintPlan.Point from,
            InlandWaterFootprintPlan.Point to,
            Vector2 worldXZ,
            ref bool found,
            ref float closestDistanceSq,
            ref float surfaceWorldY)
        {
            var segment = to.CenterXZ - from.CenterXZ;
            var lengthSq = segment.sqrMagnitude;
            var t = lengthSq > 0.0001f
                ? Mathf.Clamp01(Vector2.Dot(worldXZ - from.CenterXZ, segment) / lengthSq)
                : 0f;
            var nearest = Vector2.Lerp(from.CenterXZ, to.CenterXZ, t);
            var distanceSq = (worldXZ - nearest).sqrMagnitude;
            var radius = Mathf.Lerp(from.TargetWetHalfWidthMeters, to.TargetWetHalfWidthMeters, t);
            if (distanceSq > radius * radius || distanceSq >= closestDistanceSq)
                return;
            found = true;
            closestDistanceSq = distanceSq;
            surfaceWorldY = Mathf.Lerp(from.SurfaceWorldY, to.SurfaceWorldY, t);
        }
    }
}
