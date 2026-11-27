using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Infill: a hole ringed by four blocks is a missing block, and a block hanging off one side is a stub.
    // Close both on the grid before any street edge is emitted, so no empty ring is left behind.
    public static partial class CityStreetFirstLayout
    {
        private const int InfillPasses = 12;

        private static void InfillMissingBlocks(List<(int Ku, int Kv)> cells,
            Surface surface, Vector2 center, Vector2 u, Vector2 v, float spacing, float half)
        {
            var selected = Selection(cells);
            for (var pass = 0; pass < InfillPasses; pass++)
            {
                var added = 0;
                var keys = BoxKeys(selected);
                for (var k = 0; k < keys.Count; k++)
                {
                    var key = keys[k];
                    if (selected.Contains(key))
                        continue;
                    var ku = (int)(key >> 32);
                    var kv = (int)key;
                    // An edge bay is a missing block too: three sides is a hole open to the town edge,
                    // not a street. Water still forbids it; only the enclosed ring was filled before.
                    if (Degree(selected, ku, kv) < 3 ||
                        NearMajorWater(surface, Center(center, u, v, spacing, ku, kv), 3) ||
                        !DryGround(surface, center, u, v, spacing, half, ku, kv))
                        continue;
                    selected.Add(key);
                    cells.Add((ku, kv));
                    added++;
                }

                if (added == 0)
                    break;
            }
        }

        /// <summary>
        ///     A steep pocket ringed by blocks cannot hold a block, so open it to the outside by
        ///     removing its least-connected neighbour. A hole open to the edge is a gully, not a hole.
        /// </summary>
        private static void OpenUnbuildableHoles(List<(int Ku, int Kv)> cells,
            Surface surface, Vector2 center, Vector2 u, Vector2 v, float spacing, float half)
        {
            var selected = Selection(cells);
            for (var pass = 0; pass < InfillPasses; pass++)
            {
                var opened = 0;
                var keys = BoxKeys(selected);
                for (var k = 0; k < keys.Count; k++)
                {
                    var key = keys[k];
                    if (selected.Contains(key))
                        continue;
                    var ku = (int)(key >> 32);
                    var kv = (int)key;
                    if (!Surrounded(selected, ku, kv) ||
                        DryGround(surface, center, u, v, spacing, half, ku, kv))
                        continue;
                    var neighbour = LeastConnected(selected, ku, kv);
                    if (neighbour == 0L)
                        continue;
                    selected.Remove(neighbour);
                    RemoveCell(cells, (int)(neighbour >> 32), (int)neighbour);
                    opened++;
                }

                if (opened == 0)
                    break;
            }
        }

        /// <summary>A block ringed on one side only hangs off the row; drop it before its edges exist.</summary>
        private static void DropStubBlocks(List<CityNamedArea> blocks, Surface surface)
        {
            var selected = new HashSet<long>(blocks.Count);
            for (var i = 0; i < blocks.Count; i++)
                selected.Add(CellKey(blocks[i].gridX, blocks[i].gridZ));
            for (var pass = 0; pass < InfillPasses; pass++)
            {
                var removed = 0;
                for (var i = blocks.Count - 1; i >= 0; i--)
                {
                    if (Degree(selected, blocks[i].gridX, blocks[i].gridZ) != 1 ||
                        IsRowEnd(selected, blocks[i].gridX, blocks[i].gridZ) ||
                        NearMajorWater(surface, blocks[i].centerXZ))
                        continue;
                    selected.Remove(CellKey(blocks[i].gridX, blocks[i].gridZ));
                    blocks.RemoveAt(i);
                    removed++;
                }

                if (removed == 0)
                    break;
            }
        }

        /// <summary>An edge in the sea/lake band that crosses the shore tangent reads as an off-angle street.</summary>
        private static bool NearShoreOffAngleByClass(Surface surface, Vector2 a, Vector2 b)
        {
            var middle = (a + b) * 0.5f;
            if (!surface.CellOf(middle, out var mx, out var mz))
                return false;
            var best = float.MaxValue;
            var bx = 0;
            var bz = 0;
            var reach = Mathf.CeilToInt(150f / CellMeters);
            for (var dz = -reach; dz <= reach; dz++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var x = mx + dx;
                var z = mz + dz;
                if (!surface.InBounds(x, z))
                    continue;
                var cls = surface.ClassAt(x, z);
                if (cls != WorldWaterClass.Ocean && cls != WorldWaterClass.Lake)
                    continue;
                var distance = dx * dx + dz * dz;
                if (distance >= best)
                    continue;
                best = distance;
                bx = x;
                bz = z;
            }

            if (best == float.MaxValue)
                return false;
            var gx = surface.ClassAt(bx + 1, bz) == WorldWaterClass.Ocean ||
                     surface.ClassAt(bx + 1, bz) == WorldWaterClass.Lake ? 1f : -1f;
            var gz = surface.ClassAt(bx, bz + 1) == WorldWaterClass.Ocean ||
                     surface.ClassAt(bx, bz + 1) == WorldWaterClass.Lake ? 1f : -1f;
            var tangent = new Vector2(-gz, gx);
            var direction = b - a;
            if (tangent.sqrMagnitude < 0.1f || direction.sqrMagnitude < 0.1f)
                return false;
            var dot = Mathf.Abs(Vector2.Dot(direction.normalized, tangent.normalized));
            var angle = Mathf.Acos(Mathf.Clamp(dot, 0f, 1f)) * Mathf.Rad2Deg;
            return Mathf.Min(angle, 90f - angle) > 15f;
        }

        /// <summary>The coast keeps its frontage row: the shore street is the only street on that water.</summary>
        private static bool NearMajorWater(Surface surface, Vector2 point, int reach = 12)
        {
            if (!surface.CellOf(point, out var x, out var z))
                return false;
            for (var dz = -reach; dz <= reach; dz++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                if (!surface.InBounds(x + dx, z + dz))
                    continue;
                var cls = surface.ClassAt(x + dx, z + dz);
                if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                    return true;
            }

            return false;
        }

        private static long LeastConnected(HashSet<long> selected, int ku, int kv)
        {
            var best = 0L;
            var bestDegree = 4;
            for (var side = 0; side < 4; side++)
            {
                var key = CellKey(ku + (side == 0 ? 1 : side == 1 ? -1 : 0),
                    kv + (side == 2 ? 1 : side == 3 ? -1 : 0));
                if (!selected.Contains(key))
                    continue;
                var degree = Degree(selected, (int)(key >> 32), (int)key);
                if (degree >= bestDegree)
                    continue;
                bestDegree = degree;
                best = key;
            }

            return best;
        }

        private static void RemoveCell(List<(int Ku, int Kv)> cells, int ku, int kv)
        {
            for (var i = cells.Count - 1; i >= 0; i--)
                if (cells[i].Ku == ku && cells[i].Kv == kv)
                {
                    cells.RemoveAt(i);
                    return;
                }
        }

        private static void TrimStubBlocks(List<(int Ku, int Kv)> cells, HashSet<long> candidates,
            Surface surface, Vector2 center, Vector2 u, Vector2 v, float spacing, float half)
        {
            var selected = Selection(cells);
            for (var pass = 0; pass < InfillPasses; pass++)
            {
                var leaves = new List<long>();
                for (var i = 0; i < cells.Count; i++)
                    if (Degree(selected, cells[i].Ku, cells[i].Kv) == 1 &&
                        !IsRowEnd(selected, cells[i].Ku, cells[i].Kv) &&
                        !NearMajorWater(surface,
                            Center(center, u, v, spacing, cells[i].Ku, cells[i].Kv)))
                        leaves.Add(CellKey(cells[i].Ku, cells[i].Kv));
                if (leaves.Count == 0)
                    break;
                for (var i = 0; i < leaves.Count; i++)
                {
                    var key = leaves[i];
                    if (!selected.Contains(key))
                        continue;
                    var ku = (int)(key >> 32);
                    var kv = (int)key;
                    if (Degree(selected, ku, kv) != 1 || IsRowEnd(selected, ku, kv) ||
                        NearMajorWater(surface, Center(center, u, v, spacing, ku, kv)))
                        continue;
                    if (TryAddNotch(selected, candidates, surface, center, u, v, spacing, half, ku, kv,
                            out var notch))
                    {
                        cells.Add(notch);
                        continue;
                    }

                    // No buildable notch to thicken it: the lone block above the row goes. Its row end
                    // stays a normal row end, not a new stub.
                    selected.Remove(key);
                    cells.Remove((ku, kv));
                }
            }
        }

        private static bool TryAddNotch(HashSet<long> selected, HashSet<long> candidates, Surface surface,
            Vector2 center, Vector2 u, Vector2 v, float spacing, float half, int ku, int kv,
            out (int Ku, int Kv) added)
        {
            added = default;
            var bestKey = 0L;
            var bestDegree = 1;
            for (var side = 0; side < 4; side++)
            {
                var nku = ku + (side == 0 ? 1 : side == 1 ? -1 : 0);
                var nkv = kv + (side == 2 ? 1 : side == 3 ? -1 : 0);
                var key = CellKey(nku, nkv);
                if (selected.Contains(key) || !candidates.Contains(key) ||
                    !Buildable(surface, center, u, v, spacing, half, nku, nkv))
                    continue;
                var degree = Degree(selected, nku, nkv);
                if (degree <= bestDegree)
                    continue;
                bestDegree = degree;
                bestKey = key;
            }

            if (bestKey == 0L)
                return false;
            selected.Add(bestKey);
            added = ((int)(bestKey >> 32), (int)bestKey);
            return true;
        }

        private static bool Buildable(Surface surface, Vector2 center, Vector2 u, Vector2 v, float spacing,
            float half, int ku, int kv)
        {
            var at = Center(center, u, v, spacing, ku, kv);
            return surface.InRegion(at) && surface.StateAt(at) == 1 &&
                   !BlockHasWater(surface, at, u, v, half) &&
                   !BlockFlooded(surface, at, u, v, half);
        }

        /// <summary>A hole ringed by blocks is infilled even on steep or flood-prone ground; only water stops it.</summary>
        private static bool DryGround(Surface surface, Vector2 center, Vector2 u, Vector2 v, float spacing,
            float half, int ku, int kv)
        {
            var at = Center(center, u, v, spacing, ku, kv);
            return !BlockHasWater(surface, at, u, v, half);
        }

        private static HashSet<long> Selection(List<(int Ku, int Kv)> cells)
        {
            var selected = new HashSet<long>(cells.Count);
            for (var i = 0; i < cells.Count; i++)
                selected.Add(CellKey(cells[i].Ku, cells[i].Kv));
            return selected;
        }

        private static bool Surrounded(HashSet<long> selected, int ku, int kv) =>
            Degree(selected, ku, kv) >= 3;

        /// <summary>A straight row end is a normal block row; only a corner or side branch is a stub.</summary>
        private static bool IsRowEnd(HashSet<long> selected, int ku, int kv)
        {
            var parent = SingleNeighbour(selected, ku, kv, 0L);
            if (parent == 0L)
                return false;
            var pku = (int)(parent >> 32);
            var pkv = (int)parent;
            if (Degree(selected, pku, pkv) != 2)
                return false;
            var other = SingleNeighbour(selected, pku, pkv, CellKey(ku, kv));
            if (other == 0L)
                return true;
            var ax = pku - ku;
            var az = pkv - kv;
            var bx = (int)(other >> 32) - pku;
            var bz = (int)other - pkv;
            return ax * bx + az * bz > 0;
        }

        private static long SingleNeighbour(HashSet<long> selected, int ku, int kv, long skip)
        {
            for (var side = 0; side < 4; side++)
            {
                var key = CellKey(ku + (side == 0 ? 1 : side == 1 ? -1 : 0),
                    kv + (side == 2 ? 1 : side == 3 ? -1 : 0));
                if (key != skip && selected.Contains(key))
                    return key;
            }

            return 0L;
        }

        private static bool BlockHasWater(Surface surface, Vector2 centre, Vector2 u, Vector2 v, float half)
        {
            for (var iz = -2; iz <= 2; iz++)
            for (var ix = -2; ix <= 2; ix++)
            {
                var p = centre + u * (ix * half * 0.5f) + v * (iz * half * 0.5f);
                if (surface.IsWetAt(p))
                    return true;
            }

            return false;
        }

        private static bool BlockFlooded(Surface surface, Vector2 centre, Vector2 u, Vector2 v, float half)
        {
            for (var iz = -2; iz <= 2; iz++)
            for (var ix = -2; ix <= 2; ix++)
            {
                var p = centre + u * (ix * half * 0.5f) + v * (iz * half * 0.5f);
                if (surface.IsFloodAt(p))
                    return true;
            }

            return false;
        }

        private static List<long> BoxKeys(HashSet<long> selected)
        {
            var minKu = int.MaxValue;
            var maxKu = int.MinValue;
            var minKv = int.MaxValue;
            var maxKv = int.MinValue;
            foreach (var key in selected)
            {
                var ku = (int)(key >> 32);
                var kv = (int)key;
                minKu = Mathf.Min(minKu, ku);
                maxKu = Mathf.Max(maxKu, ku);
                minKv = Mathf.Min(minKv, kv);
                maxKv = Mathf.Max(maxKv, kv);
            }

            var keys = new List<long>((maxKu - minKu + 1) * (maxKv - minKv + 1));
            for (var ku = minKu; ku <= maxKu; ku++)
            for (var kv = minKv; kv <= maxKv; kv++)
                keys.Add(CellKey(ku, kv));
            return keys;
        }

        private static int Degree(HashSet<long> selected, int ku, int kv)
        {
            var count = 0;
            for (var side = 0; side < 4; side++)
                if (selected.Contains(CellKey(ku + (side == 0 ? 1 : side == 1 ? -1 : 0),
                        kv + (side == 2 ? 1 : side == 3 ? -1 : 0))))
                    count++;
            return count;
        }
    }
}
