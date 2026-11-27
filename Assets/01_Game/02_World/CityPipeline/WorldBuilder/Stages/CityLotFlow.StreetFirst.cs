using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        /// <summary>
        ///     Trim a rotated street-first block to its largest dry rectangle in the block's own
        ///     frame. An axis-aligned trim would let the grid streets cross the lots.
        /// </summary>
        private static bool StreetFirstBlockDry(LandformField field, HydrologyPlan plan, byte[] waterMask,
            float seaLevel, byte[] sites, byte mask, CityNamedArea block)
        {
            var outline = block.outlineXZ;
            if (outline == null || outline.Length < 4)
                return false;
            var origin = outline[0];
            var u = outline[1] - outline[0];
            var v = outline[3] - outline[0];
            var width = u.magnitude;
            var height = v.magnitude;
            if (width < 1f || height < 1f)
                return false;
            u /= width;
            v /= height;
            var step = Mathf.Max(4f, field.CellSize);
            var nx = Mathf.Max(1, Mathf.CeilToInt(width / step));
            var nz = Mathf.Max(1, Mathf.CeilToInt(height / step));
            var dry = new bool[nx * nz];
            var any = false;
            var all = true;
            for (var z = 0; z < nz; z++)
            for (var x = 0; x < nx; x++)
            {
                var point = origin + u * ((x + 0.5f) * width / nx) + v * ((z + 0.5f) * height / nz);
                var ix = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
                var iz = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
                var ok = InGrid(field, ix, iz) &&
                         IsDryCell(field, plan, waterMask, seaLevel, sites, mask, iz * field.Width + ix);
                dry[z * nx + x] = ok;
                any |= ok;
                all &= ok;
            }

            if (!any)
                return false;
            if (all)
                return true;
            if (!LargestDryRect(dry, nx, nz, out var bx0, out var bz0, out var bx1, out var bz1))
                return false;
            var left = bx0 * width / nx;
            var right = (bx1 + 1) * width / nx;
            var top = bz0 * height / nz;
            var bottom = (bz1 + 1) * height / nz;
            if (right - left < 12f || bottom - top < 12f)
                return false;
            var corners = new[]
            {
                origin + u * left + v * top, origin + u * right + v * top,
                origin + u * right + v * bottom, origin + u * left + v * bottom
            };
            var min = corners[0];
            var max = corners[0];
            for (var i = 1; i < corners.Length; i++)
            {
                min = Vector2.Min(min, corners[i]);
                max = Vector2.Max(max, corners[i]);
            }

            block.outlineXZ = corners;
            block.boundsXZ = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            block.centerXZ = (min + max) * 0.5f;
            block.areaSquareMeters = (right - left) * (bottom - top);
            block.OpenFrontage = new[]
            {
                corners[0], corners[1], corners[1], corners[2],
                corners[2], corners[3], corners[3], corners[0]
            };
            return true;
        }

        private static bool InsideOutline(Vector2 point, IReadOnlyList<Vector2> outline)
        {
            var inside = false;
            var j = outline.Count - 1;
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
                j = i;
            }

            return inside;
        }
    }
}
