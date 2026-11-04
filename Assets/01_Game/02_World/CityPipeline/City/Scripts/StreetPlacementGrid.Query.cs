using System;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Query half of <see cref="StreetPlacementGrid" />: layer/flag tests, occupancy writes and
    ///     allocation-free disc / rect / segment scans. Every scan samples each cell the item can
    ///     touch (widened by half a cell diagonal), so a rejection is never a false negative.
    /// </summary>
    public sealed partial class StreetPlacementGrid
    {
        /// <summary>True when <paramref name="kind" /> is one of the bits in <paramref name="layer" />.</summary>
        public static bool Is(StreetCellKind kind, StreetLayer layer) =>
            layer != StreetLayer.None && ((int)layer & (1 << (int)kind)) != 0;

        /// <summary>Item-item overlap check plus kind and overlay gate for a disc. Allocation-free.</summary>
        /// <param name="center">Item centre in world XZ.</param>
        /// <param name="radius">Item radius; every cell the disc touches must pass.</param>
        /// <param name="required">Accepted kinds. <see cref="StreetLayer.None" /> accepts any kind, including unset.</param>
        /// <param name="blockedKinds">Kinds that reject the item even when <paramref name="required" /> would allow them.</param>
        /// <param name="blockedFlags">Overlay flags that reject the item (junction, occupancy, ...).</param>
        public bool Fits(Vector2 center, float radius, StreetLayer required, StreetLayer blockedKinds,
            StreetGridFlags blockedFlags)
        {
            return FitsCircle(center, radius, required, blockedKinds, blockedFlags);
        }

        public bool FitsRect(Rect rectXZ, float radius, StreetLayer required, StreetLayer blockedKinds,
            StreetGridFlags blockedFlags)
        {
            return ScanRect(rectXZ, radius, required, blockedKinds, blockedFlags);
        }

        public bool FitsSegment(Vector2 a, Vector2 b, float radius, StreetLayer required,
            StreetLayer blockedKinds, StreetGridFlags blockedFlags)
        {
            var reach = radius + HalfCellDiagonalMeters;
            var minX = Mathf.Min(a.x, b.x) - reach;
            var maxX = Mathf.Max(a.x, b.x) + reach;
            var minZ = Mathf.Min(a.y, b.y) - reach;
            var maxZ = Mathf.Max(a.y, b.y) + reach;
            CellRange(minX, minZ, maxX, maxZ, out var x0, out var y0, out var x1, out var y1);
            var limitSq = reach * reach;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    var center = CellCenter(cx, cy);
                    if (DistanceToSegmentSquared(center, a, b) > limitSq)
                        continue;
                    if (!CellFits(cx, cy, required, blockedKinds, blockedFlags))
                        return false;
                }
            }

            return true;
        }

        /// <summary>True when any cell touched by the disc carries one of the kinds or flags.</summary>
        public bool AnyCircle(Vector2 center, float radius, StreetLayer kinds, StreetGridFlags flags)
        {
            if (kinds == StreetLayer.None && flags == StreetGridFlags.None)
                return false;
            var reach = radius + HalfCellDiagonalMeters;
            CellRange(center.x - reach, center.y - reach, center.x + reach, center.y + reach,
                out var x0, out var y0, out var x1, out var y1);
            var limitSq = reach * reach;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if ((CellCenter(cx, cy) - center).sqrMagnitude > limitSq)
                        continue;
                    if (Is(KindAtCell(cx, cy), kinds) || (FlagsAtCell(cx, cy) & flags) != 0)
                        return true;
                }
            }

            return false;
        }

        /// <summary>True when any cell touched by the rect carries one of the kinds or flags.</summary>
        public bool AnyIn(Rect rectXZ, StreetLayer kinds, StreetGridFlags flags)
        {
            if (kinds == StreetLayer.None && flags == StreetGridFlags.None)
                return false;
            var reach = HalfCellDiagonalMeters;
            CellRange(rectXZ.xMin - reach, rectXZ.yMin - reach, rectXZ.xMax + reach, rectXZ.yMax + reach,
                out var x0, out var y0, out var x1, out var y1);
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if (DistanceToRect(CellCenter(cx, cy), rectXZ) > reach)
                        continue;
                    if (Is(KindAtCell(cx, cy), kinds) || (FlagsAtCell(cx, cy) & flags) != 0)
                        return true;
                }
            }

            return false;
        }

        /// <summary>Stamp occupancy over every cell the disc touches. Returns the cells written.</summary>
        public int Occupy(Vector2 center, float radius, StreetGridFlags flags)
        {
            if (flags == StreetGridFlags.None)
                return 0;
            var reach = radius + HalfCellDiagonalMeters;
            CellRange(center.x - reach, center.y - reach, center.x + reach, center.y + reach,
                out var x0, out var y0, out var x1, out var y1);
            var limitSq = reach * reach;
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    var delta = CellCenter(cx, cy) - center;
                    if (delta.sqrMagnitude > limitSq)
                        continue;
                    if (OrFlags(cx, cy, flags))
                        written++;
                }
            }

            return written;
        }

        public int OccupyRect(Rect rectXZ, float radius, StreetGridFlags flags)
        {
            if (flags == StreetGridFlags.None)
                return 0;
            var reach = radius + HalfCellDiagonalMeters;
            CellRange(rectXZ.xMin - reach, rectXZ.yMin - reach, rectXZ.xMax + reach, rectXZ.yMax + reach,
                out var x0, out var y0, out var x1, out var y1);
            var written = 0;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if (DistanceToRect(CellCenter(cx, cy), rectXZ) > reach)
                        continue;
                    if (OrFlags(cx, cy, flags))
                        written++;
                }
            }

            return written;
        }

        /// <summary>
        ///     Kind histogram plus the two flag counts the build report needs, in ONE pass over
        ///     the allocated chunks. Counting them separately walked ~25 M words three times.
        /// </summary>
        public void CountKindsAndFlags(int[] counts, out int junctionCells, out int doorPathCells)
        {
            junctionCells = 0;
            doorPathCells = 0;
            for (var c = 0; c < _chunks.Length; c++)
            {
                var chunk = _chunks[c];
                if (chunk == null)
                    continue;
                for (var i = 0; i < chunk.Length; i++)
                {
                    var word = chunk[i];
                    if (counts != null && counts.Length >= 8)
                        counts[word & KindMask]++;
                    var flags = (word >> FlagShift) & FlagMask;
                    if ((flags & (int)StreetGridFlags.Junction) != 0)
                        junctionCells++;
                    if ((flags & (int)StreetGridFlags.DoorPath) != 0)
                        doorPathCells++;
                }
            }
        }

        /// <summary>
        ///     Drop dynamic overlay bits (the occupancy layer) while keeping every static layer.
        ///     Used when one placement pass is measured or re-run on the same raster.
        /// </summary>
        public int ClearFlags(StreetGridFlags flags)
        {
            if (flags == StreetGridFlags.None)
                return 0;
            var cleared = 0;
            for (var c = 0; c < _chunks.Length; c++)
            {
                var chunk = _chunks[c];
                if (chunk == null)
                    continue;
                for (var i = 0; i < chunk.Length; i++)
                {
                    var word = chunk[i];
                    var rest = FlagsOf(word) & ~flags;
                    var next = (ushort)((word & (KindMask | (CentreKindMask << CentreKindShift))) |
                                        ((int)rest << FlagShift));
                    if (next == word)
                        continue;
                    chunk[i] = next;
                    cleared++;
                }
            }

            return cleared;
        }

        private bool FitsCircle(Vector2 center, float radius, StreetLayer required, StreetLayer blockedKinds,
            StreetGridFlags blockedFlags)
        {
            var reach = radius + HalfCellDiagonalMeters;
            CellRange(center.x - reach, center.y - reach, center.x + reach, center.y + reach,
                out var x0, out var y0, out var x1, out var y1);
            var limitSq = reach * reach;
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    var delta = CellCenter(cx, cy) - center;
                    if (delta.sqrMagnitude > limitSq)
                        continue;
                    if (!CellFits(cx, cy, required, blockedKinds, blockedFlags))
                        return false;
                }
            }

            return true;
        }

        private bool ScanRect(Rect rectXZ, float radius, StreetLayer required, StreetLayer blockedKinds,
            StreetGridFlags blockedFlags)
        {
            var reach = radius + HalfCellDiagonalMeters;
            CellRange(rectXZ.xMin - reach, rectXZ.yMin - reach, rectXZ.xMax + reach, rectXZ.yMax + reach,
                out var x0, out var y0, out var x1, out var y1);
            for (var cy = y0; cy <= y1; cy++)
            {
                for (var cx = x0; cx <= x1; cx++)
                {
                    if (DistanceToRect(CellCenter(cx, cy), rectXZ) > reach)
                        continue;
                    if (!CellFits(cx, cy, required, blockedKinds, blockedFlags))
                        return false;
                }
            }

            return true;
        }

        private bool CellFits(int cx, int cy, StreetLayer required, StreetLayer blockedKinds,
            StreetGridFlags blockedFlags)
        {
            var word = ReadWord(cx, cy);
            var kind = (StreetCellKind)(word & KindMask);
            if (required != StreetLayer.None)
            {
                if (kind == StreetCellKind.Unset || !Is(kind, required))
                    return false;
            }

            if (blockedKinds != StreetLayer.None && Is(kind, blockedKinds))
                return false;
            var flags = FlagsOf(word);
            return blockedFlags == StreetGridFlags.None || (flags & blockedFlags) == 0;
        }

        internal static float DistanceToRect(Vector2 p, Rect rect)
        {
            var dx = Mathf.Max(Mathf.Max(rect.xMin - p.x, 0f), p.x - rect.xMax);
            var dz = Mathf.Max(Mathf.Max(rect.yMin - p.y, 0f), p.y - rect.yMax);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        internal static float DistanceToSegmentSquared(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = Vector2.Dot(ab, ab);
            if (lengthSq < 1e-9f)
                return (p - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq);
            return (p - (a + ab * t)).sqrMagnitude;
        }
    }
}
