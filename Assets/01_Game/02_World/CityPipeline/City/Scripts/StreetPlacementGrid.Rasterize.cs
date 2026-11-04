using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Rasterisation half of <see cref="StreetPlacementGrid" />: rects, polylines, polygons,
    ///     discs and overlay flags, all conservative (a cell is marked when geometry touches any
    ///     part of it). Called once per city hub by the BuildStreetPlacementGrid stage; never per frame.
    /// </summary>
    public sealed partial class StreetPlacementGrid
    {
        private static readonly List<float> ScanHits = new(64);

        /// <summary>Mark every cell the rect touches. Kind is exclusive: the last stamp wins.</summary>
        public int StampKindRect(Rect rectXZ, StreetCellKind kind)
        {
            var reach = HalfCellDiagonalMeters;
            CellRange(rectXZ.xMin - reach, rectXZ.yMin - reach, rectXZ.xMax + reach, rectXZ.yMax + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                if (!RectSpan(rectXZ, reach, CellCenter(0, cy).y, out var min, out var max))
                    continue;
                var cxStart = Mathf.Max(x0, CellFromCentre(min, ceil: true));
                var cxEnd = Mathf.Min(x1, CellFromCentre(max, ceil: false));
                written += WriteKindRow(cy, cxStart, cxEnd, kind);
            }

            return written;
        }

        /// <summary>Mark cells the rect touches, but only where the existing kind is one of <paramref name="allowed" />.</summary>
        public int StampKindRectWhere(Rect rectXZ, StreetCellKind kind, Func<StreetCellKind, bool> allowed)
        {
            if (allowed == null)
                return 0;
            var reach = HalfCellDiagonalMeters;
            CellRange(rectXZ.xMin - reach, rectXZ.yMin - reach, rectXZ.xMax + reach, rectXZ.yMax + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                if (!RectSpan(rectXZ, reach, CellCenter(0, cy).y, out var min, out var max))
                    continue;
                var cxStart = Mathf.Max(x0, CellFromCentre(min, ceil: true));
                var cxEnd = Mathf.Min(x1, CellFromCentre(max, ceil: false));
                for (var cx = cxStart; cx <= cxEnd; cx++)
                    if (WriteKindIf(cx, cy, kind, allowed))
                        written++;
            }

            return written;
        }

        /// <summary>Horizontal extent of a rect widened by <paramref name="reach" /> at one row.</summary>
        private static bool RectSpan(Rect rect, float reach, float z, out float min, out float max)
        {
            min = float.NegativeInfinity;
            max = float.PositiveInfinity;
            var dz = z < rect.yMin ? rect.yMin - z : z > rect.yMax ? z - rect.yMax : 0f;
            if (dz > reach)
                return false;
            var dx = dz <= 0f ? reach : Mathf.Sqrt(Mathf.Max(0f, reach * reach - dz * dz));
            min = rect.xMin - dx;
            max = rect.xMax + dx;
            return true;
        }

        /// <summary>Mark every cell within <paramref name="halfWidth" /> of a polyline, as one capsule per segment.</summary>
        public int StampKindPolyline(IReadOnlyList<Vector2> pointsXZ, float halfWidth, StreetCellKind kind)
        {
            if (pointsXZ == null || pointsXZ.Count == 0)
                return 0;
            if (pointsXZ.Count == 1)
                return StampKindDisc(pointsXZ[0], halfWidth, kind);

            var written = 0;
            for (var i = 1; i < pointsXZ.Count; i++)
                written += StampKindSegment(pointsXZ[i - 1], pointsXZ[i], halfWidth, kind);
            return written;
        }

        /// <summary>
        ///     Mark one road segment's carriageway, kerb and sidewalk in a SINGLE pass. Three
        ///     separate broad-to-narrow stamps would run the same cell loop three times; this
        ///     computes the distance once and writes the narrowest band the cell touches.
        /// </summary>
        /// <remarks>
        ///     The BAND is decided at the cell centre (no half-diagonal inflation); only the
        ///     INCLUDED area is widened, so a cell that merely touches the kerb from the footpath
        ///     stays Sidewalk. Inflating the band thresholds put the whole outer 0.35 m of the
        ///     footpath into the kerb layer, which rejected a P4 signal 0.5 m inside the footpath
        ///     edge even though its point is on the sidewalk. Coverage is still conservative: a
        ///     cell touching the road is always written.
        /// </remarks>
        public int StampRoadSegment(Vector2 a, Vector2 b, float carriagewayHalfWidth,
            float kerbHalfWidth, float sidewalkHalfWidth)
        {
            var outer = Mathf.Max(0.1f, sidewalkHalfWidth);
            var reach = outer + HalfCellDiagonalMeters;
            var carriageway = Mathf.Max(0.1f, carriagewayHalfWidth);
            var kerbOuter = Mathf.Max(carriageway, kerbHalfWidth);
            var sideOuter = kerbOuter + outer;
            var diagonal = HalfCellDiagonalMeters;
            CellRange(Mathf.Min(a.x, b.x) - reach, Mathf.Min(a.y, b.y) - reach,
                Mathf.Max(a.x, b.x) + reach, Mathf.Max(a.y, b.y) + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                var z = CellCenter(0, cy).y;
                if (!CapsuleSpan(a, b, reach, z, out var outerMin, out var outerMax))
                    continue;
                var cxStart = Mathf.Max(x0, CellFromCentre(outerMin, ceil: true));
                var cxEnd = Mathf.Min(x1, CellFromCentre(outerMax, ceil: false));
                if (cxEnd < cxStart)
                    continue;

                // Conservative spans (widened) decide which band a cell may REACH; exact spans
                // decide which band its CENTRE is in.
                var hasConsCarriageway = CapsuleSpan(a, b, carriageway + diagonal, z,
                    out var consCwMin, out var consCwMax);
                var hasConsKerb = CapsuleSpan(a, b, kerbOuter + diagonal, z,
                    out var consKerbMin, out var consKerbMax);
                var hasExactCarriageway = CapsuleSpan(a, b, carriageway, z, out var cwMin, out var cwMax);
                var hasExactKerb = CapsuleSpan(a, b, kerbOuter, z, out var kerbMin, out var kerbMax);
                var hasExactSidewalk = CapsuleSpan(a, b, sideOuter, z, out var sideMin, out var sideMax);
                for (var cx = cxStart; cx <= cxEnd; cx++)
                {
                    var x = _originX + (cx + 0.5f) * _cellSize;
                    var conservative = hasConsCarriageway && x >= consCwMin && x <= consCwMax
                        ? StreetCellKind.Carriageway
                        : hasConsKerb && x >= consKerbMin && x <= consKerbMax
                            ? StreetCellKind.Kerb
                            : StreetCellKind.Sidewalk;
                    var exact = hasExactCarriageway && x >= cwMin && x <= cwMax
                        ? StreetCellKind.Carriageway
                        : hasExactKerb && x >= kerbMin && x <= kerbMax
                            ? StreetCellKind.Kerb
                            : hasExactSidewalk && x >= sideMin && x <= sideMax
                                ? StreetCellKind.Sidewalk
                                : StreetCellKind.Unset;
                    if (WriteKind(cx, cy, conservative, exact))
                        written++;
                }
            }

            return written;
        }

        /// <summary>First/last cell whose CENTRE lies in [coordinate, ...].</summary>
        private int CellFromCentre(float coordinate, bool ceil)
        {
            var value = (coordinate - _originX) / _cellSize - 0.5f;
            return ceil ? Mathf.CeilToInt(value - 1e-4f) : Mathf.FloorToInt(value + 1e-4f);
        }

        /// <summary>
        ///     Horizontal extent of one capsule (a segment swept by a disc) at a given row. The
        ///     capsule is convex, so its intersection with a row is one interval; row-filling turns
        ///     the old per-cell distance test into ~3 interval solves per row.
        /// </summary>
        private static bool CapsuleSpan(Vector2 a, Vector2 b, float radius, float z,
            out float min, out float max)
        {
            min = float.PositiveInfinity;
            max = float.NegativeInfinity;
            AddDiscSpan(a, radius, z, ref min, ref max);
            AddDiscSpan(b, radius, z, ref min, ref max);
            var dx = b.x - a.x;
            var dz = b.y - a.y;
            var length = Mathf.Sqrt(dx * dx + dz * dz);
            if (length > 1e-6f)
            {
                var nx = -dz / length * radius;
                var nz = dx / length * radius;
                AddEdgeSpan(a.x + nx, a.y + nz, b.x + nx, b.y + nz, z, ref min, ref max);
                AddEdgeSpan(b.x + nx, b.y + nz, b.x - nx, b.y - nz, z, ref min, ref max);
                AddEdgeSpan(b.x - nx, b.y - nz, a.x - nx, a.y - nz, z, ref min, ref max);
                AddEdgeSpan(a.x - nx, a.y - nz, a.x + nx, a.y + nz, z, ref min, ref max);
            }

            return max >= min;
        }

        private static void AddDiscSpan(Vector2 centre, float radius, float z,
            ref float min, ref float max)
        {
            var dy = z - centre.y;
            if (dy < -radius || dy > radius)
                return;
            var half = Mathf.Sqrt(Mathf.Max(0f, radius * radius - dy * dy));
            min = Mathf.Min(min, centre.x - half);
            max = Mathf.Max(max, centre.x + half);
        }

        private static void AddEdgeSpan(float x0, float y0, float x1, float y1, float z,
            ref float min, ref float max)
        {
            if ((y0 <= z && y1 >= z) || (y1 <= z && y0 >= z))
            {
                if (Mathf.Abs(y1 - y0) < 1e-6f)
                {
                    min = Mathf.Min(min, Mathf.Min(x0, x1));
                    max = Mathf.Max(max, Mathf.Max(x0, x1));
                    return;
                }

                var x = x0 + (x1 - x0) * (z - y0) / (y1 - y0);
                min = Mathf.Min(min, x);
                max = Mathf.Max(max, x);
            }
        }

        /// <summary>One pass over a road polyline: every segment's three bands at once.</summary>
        public int StampRoadPolyline(IReadOnlyList<Vector2> pointsXZ, float carriagewayHalfWidth,
            float kerbHalfWidth, float sidewalkHalfWidth)
        {
            if (pointsXZ == null || pointsXZ.Count < 2)
                return 0;
            var written = 0;
            for (var i = 1; i < pointsXZ.Count; i++)
                written += StampRoadSegment(pointsXZ[i - 1], pointsXZ[i], carriagewayHalfWidth,
                    kerbHalfWidth, sidewalkHalfWidth);
            return written;
        }

        /// <summary>Mark every cell the segment's <paramref name="halfWidth" /> capsule touches.</summary>
        public int StampKindSegment(Vector2 a, Vector2 b, float halfWidth, StreetCellKind kind)
        {
            var reach = Mathf.Max(0f, halfWidth) + HalfCellDiagonalMeters;
            var limitSq = reach * reach;
            CellRange(Mathf.Min(a.x, b.x) - reach, Mathf.Min(a.y, b.y) - reach,
                Mathf.Max(a.x, b.x) + reach, Mathf.Max(a.y, b.y) + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if (DistanceToSegmentSquared(CellCenter(cx, cy), a, b) > limitSq)
                        continue;
                    if (WriteKind(cx, cy, kind))
                        written++;
                }
            }

            return written;
        }

        /// <summary>Mark every cell the disc touches.</summary>
        public int StampKindDisc(Vector2 center, float radius, StreetCellKind kind)
        {
            var reach = Mathf.Max(0f, radius) + HalfCellDiagonalMeters;
            var limitSq = reach * reach;
            CellRange(center.x - reach, center.y - reach, center.x + reach, center.y + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if ((CellCenter(cx, cy) - center).sqrMagnitude > limitSq)
                        continue;
                    if (WriteKind(cx, cy, kind))
                        written++;
                }
            }

            return written;
        }

        /// <summary>
        ///     Fill a simple polygon's interior row by row, then stamp its edges so a boundary cell is
        ///     included even when the row centre misses it. Concave polygons are fine; holes are not.
        /// </summary>
        public int StampKindPolygon(IReadOnlyList<Vector2> polygonXZ, StreetCellKind kind)
        {
            if (polygonXZ == null || polygonXZ.Count < 3)
                return 0;

            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            for (var i = 0; i < polygonXZ.Count; i++)
            {
                var p = polygonXZ[i];
                minX = Mathf.Min(minX, p.x);
                minZ = Mathf.Min(minZ, p.y);
                maxX = Mathf.Max(maxX, p.x);
                maxZ = Mathf.Max(maxZ, p.y);
            }

            CellRange(minX, minZ, maxX, maxZ, out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                var y = CellCenter(0, cy).y;
                ScanHits.Clear();
                CollectRowHits(polygonXZ, y);
                if (ScanHits.Count < 2)
                    continue;
                ScanHits.Sort();
                for (var h = 0; h + 1 < ScanHits.Count; h += 2)
                {
                    var left = ScanHits[h];
                    var right = ScanHits[h + 1];
                    var cxLeft = Mathf.Max(x0, (int)Math.Floor((left - OriginXZ.x) / CellSizeMeters));
                    var cxRight = Mathf.Min(x1, (int)Math.Floor((right - OriginXZ.x) / CellSizeMeters));
                    for (var cx = cxLeft; cx <= cxRight; cx++)
                        if (WriteKind(cx, cy, kind))
                            written++;
                }
            }

            for (var i = 0; i < polygonXZ.Count; i++)
                written += StampKindSegment(polygonXZ[i], polygonXZ[(i + 1) % polygonXZ.Count], 0f, kind);
            return written;
        }

        /// <summary>
        ///     Fill a polygon's interior without inflating its boundary. Used for a district block
        ///     whose outline is exactly the sidewalk edge: inflating it would repaint the kerb strip
        ///     on the road side, and the road bands already cover the boundary cells.
        /// </summary>
        public int StampKindPolygonFill(IReadOnlyList<Vector2> polygonXZ, StreetCellKind kind)
        {
            if (polygonXZ == null || polygonXZ.Count < 3)
                return 0;

            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            for (var i = 0; i < polygonXZ.Count; i++)
            {
                var p = polygonXZ[i];
                minX = Mathf.Min(minX, p.x);
                minZ = Mathf.Min(minZ, p.y);
                maxX = Mathf.Max(maxX, p.x);
                maxZ = Mathf.Max(maxZ, p.y);
            }

            CellRange(minX, minZ, maxX, maxZ, out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                var y = OriginXZ.y + (cy + 0.5f) * CellSizeMeters;
                ScanHits.Clear();
                CollectRowHits(polygonXZ, y);
                if (ScanHits.Count < 2)
                    continue;
                ScanHits.Sort();
                for (var h = 0; h + 1 < ScanHits.Count; h += 2)
                {
                    var left = ScanHits[h];
                    var right = ScanHits[h + 1];
                    var cxLeft = Mathf.Max(x0, (int)Math.Ceiling((left - OriginXZ.x) / CellSizeMeters));
                    var cxRight = Mathf.Min(x1, (int)Math.Floor((right - OriginXZ.x) / CellSizeMeters));
                    written += WriteKindRow(cy, cxLeft, cxRight, kind);
                }
            }

            return written;
        }

        /// <summary>OR an overlay flag into every cell the rect touches.</summary>
        public int StampFlagsRect(Rect rectXZ, StreetGridFlags flags)
        {
            if (flags == StreetGridFlags.None)
                return 0;
            var reach = HalfCellDiagonalMeters;
            CellRange(rectXZ.xMin - reach, rectXZ.yMin - reach, rectXZ.xMax + reach, rectXZ.yMax + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                if (!RectSpan(rectXZ, reach, CellCenter(0, cy).y, out var min, out var max))
                    continue;
                var cxStart = Mathf.Max(x0, CellFromCentre(min, ceil: true));
                var cxEnd = Mathf.Min(x1, CellFromCentre(max, ceil: false));
                for (var cx = cxStart; cx <= cxEnd; cx++)
                    if (OrFlags(cx, cy, flags))
                        written++;
            }

            return written;
        }

        /// <summary>OR an overlay flag into every cell the disc touches.</summary>
        public int StampFlagsDisc(Vector2 center, float radius, StreetGridFlags flags)
        {
            if (flags == StreetGridFlags.None)
                return 0;
            var reach = Mathf.Max(0f, radius) + HalfCellDiagonalMeters;
            var limitSq = reach * reach;
            CellRange(center.x - reach, center.y - reach, center.x + reach, center.y + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if ((CellCenter(cx, cy) - center).sqrMagnitude > limitSq)
                        continue;
                    if (OrFlags(cx, cy, flags))
                        written++;
                }
            }

            return written;
        }

        /// <summary>OR an overlay flag into every cell the segment's capsule touches.</summary>
        public int StampFlagsSegment(Vector2 a, Vector2 b, float halfWidth, StreetGridFlags flags)
        {
            if (flags == StreetGridFlags.None)
                return 0;
            var reach = Mathf.Max(0f, halfWidth) + HalfCellDiagonalMeters;
            var limitSq = reach * reach;
            CellRange(Mathf.Min(a.x, b.x) - reach, Mathf.Min(a.y, b.y) - reach,
                Mathf.Max(a.x, b.x) + reach, Mathf.Max(a.y, b.y) + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if (DistanceToSegmentSquared(CellCenter(cx, cy), a, b) > limitSq)
                        continue;
                    if (OrFlags(cx, cy, flags))
                        written++;
                }
            }

            return written;
        }

        /// <summary>OR an overlay flag into every cell the polyline touches.</summary>
        public int StampFlagsPolyline(IReadOnlyList<Vector2> pointsXZ, float halfWidth, StreetGridFlags flags)
        {
            if (pointsXZ == null || pointsXZ.Count == 0 || flags == StreetGridFlags.None)
                return 0;
            if (pointsXZ.Count == 1)
                return StampFlagsDisc(pointsXZ[0], halfWidth, flags);

            var written = 0;
            for (var i = 1; i < pointsXZ.Count; i++)
                written += StampFlagsSegment(pointsXZ[i - 1], pointsXZ[i], halfWidth, flags);
            return written;
        }

        private static void CollectRowHits(IReadOnlyList<Vector2> polygonXZ, float y)
        {
            for (var i = 0; i < polygonXZ.Count; i++)
            {
                var a = polygonXZ[i];
                var b = polygonXZ[(i + 1) % polygonXZ.Count];
                if ((a.y <= y) == (b.y <= y))
                    continue;
                var t = (y - a.y) / (b.y - a.y);
                ScanHits.Add(a.x + (b.x - a.x) * t);
            }
        }
    }
}
