#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal sealed class LayoutSignBand
        {
            internal string Id;
            internal string Axis;
            internal float Line;
            internal float Start;
            internal float Width;
            internal float BottomY;
            internal float Height;
        }

        private static bool TryReadSignBands(
            LayoutDocument document, LayoutPlan plan, out string error)
        {
            error = null;
            var bands = LayoutOptionalArray(document.Exterior, "signBands", "$.exterior");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < bands.Count; i++)
            {
                var field = "$.exterior.signBands[" + i + "]";
                try
                {
                    var band = ReadSignBand(bands[i], field, plan.Grid);
                    if (!ids.Add(band.Id))
                        throw new LayoutException(field + ".id",
                            "duplicate sign band id '" + band.Id + "'");
                    plan.SignBands.Add(band);
                }
                catch (LayoutException ex)
                {
                    error = ex.Field + ": " + ex.Message;
                    return false;
                }
            }

            return true;
        }

        private static LayoutSignBand ReadSignBand(object node, string field, float grid)
        {
            var map = LayoutObject(node, field);
            var band = new LayoutSignBand
            {
                Id = LayoutString(map, "id", field),
                Axis = LayoutString(map, "axis", field),
                Line = LayoutFloat(map, "line", field),
                Start = LayoutFloat(map, "start", field),
                Width = LayoutFloat(map, "width", field),
                BottomY = LayoutFloat(map, "bottomY", field),
                Height = LayoutFloat(map, "height", field)
            };
            if (band.Axis != "x" && band.Axis != "z")
                throw new LayoutException(field + ".axis", "must be 'x' or 'z'");
            if (band.Width <= 0f)
                throw new LayoutException(field + ".width", "must be positive");
            if (band.Height <= 0f)
                throw new LayoutException(field + ".height", "must be positive");
            if (band.BottomY < 0f)
                throw new LayoutException(field + ".bottomY", "must not be negative");
            CheckGrid(band.Line, field + ".line", grid);
            CheckGrid(band.Start, field + ".start", grid);
            CheckGrid(band.Width, field + ".width", grid);
            return band;
        }

        private static bool TryBuildSignBands(LayoutPlan plan, out string error)
        {
            error = null;
            for (var i = 0; i < plan.SignBands.Count; i++)
            {
                var band = plan.SignBands[i];
                if (!TrySignBandWall(plan, band, out var normal, out error))
                {
                    error = "$.exterior.signBands[" + i + "]: " + error;
                    return false;
                }

                AddSignBandPieces(plan, band, normal);
            }

            return true;
        }

        private static void AddSignBandPieces(LayoutPlan plan, LayoutSignBand band, Vector2 normal)
        {
            var offset = WallThickness * 0.5f + plan.SignBandThickness * 0.5f;
            var cursor = band.Start;
            foreach (var width in SignBandWidths(plan, band.Width))
            {
                var middle = cursor + width * 0.5f;
                var position = band.Axis == "x"
                    ? new Vector3(middle, plan.FoundationTop + band.BottomY,
                        band.Line + normal.y * offset)
                    : new Vector3(band.Line + normal.x * offset,
                        plan.FoundationTop + band.BottomY, middle);
                AddLayoutPlacement(plan, "SignBands/" + band.Id,
                    "sign_band_w" + LayoutCm(width) + "_h" + LayoutCm(band.Height),
                    "SignBand_" + band.Id + "_" + band.Axis + "_" + F(band.Line) + "_" +
                    F(cursor),
                    position, LayoutAxisRotation(band.Axis));
                cursor += width;
            }
        }

        private static IEnumerable<float> SignBandWidths(LayoutPlan plan, float total)
        {
            var remaining = total;
            foreach (var size in plan.TrimLengths)
                while (remaining >= size - 0.005f)
                {
                    remaining -= size;
                    yield return size;
                }

            if (remaining > 0.005f)
                yield return remaining;
        }

        /// <summary>
        ///     The band must sit on an exterior wall face for its whole width and height: a storey
        ///     wall or a raised block wall. The normal points away from that wall's outline.
        /// </summary>
        private static bool TrySignBandWall(
            LayoutPlan plan, LayoutSignBand band, out Vector2 normal, out string error)
        {
            normal = Vector2.zero;
            error = null;
            var end = band.Start + band.Width;
            var top = band.BottomY + band.Height;
            foreach (var level in plan.Document.Levels)
            {
                if (band.BottomY < level.FloorY - 1e-4f ||
                    top > level.FloorY + plan.StoreyHeight + 1e-4f)
                    continue;
                if (!TryOutlineSegmentNormal(PlanPoints(level.Outline), band.Axis, band.Line,
                        band.Start, end, out normal))
                    continue;
                return true;
            }

            foreach (var roof in plan.Roofs)
            {
                if (!roof.RaiseWalls || band.BottomY < roof.WallTop - 1e-4f ||
                    top > roof.EaveY + 1e-4f)
                    continue;
                if (TryOutlineSegmentNormal(roof.Outline, band.Axis, band.Line, band.Start, end,
                        out normal))
                    return true;
            }

            error = "no exterior wall behind " + band.Axis + "@" + band.Line + " " +
                    band.Start + ".." + end + " y=" + band.BottomY + ".." + top;
            return false;
        }

        private static List<Vector2> PlanPoints(List<LayoutPoint> outline)
        {
            var points = new List<Vector2>(outline.Count);
            foreach (var point in outline)
                points.Add(new Vector2(point.X, point.Z));
            return points;
        }

        private static bool TryOutlineSegmentNormal(
            List<Vector2> outline, string axis, float line, float start, float end,
            out Vector2 normal)
        {
            normal = Vector2.zero;
            var best = 0f;
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                var alongX = Math.Abs(a.y - b.y) < 1e-5f;
                if ((alongX ? "x" : "z") != axis)
                    continue;
                var edgeLine = alongX ? a.y : a.x;
                var lo = alongX ? Mathf.Min(a.x, b.x) : Mathf.Min(a.y, b.y);
                var hi = alongX ? Mathf.Max(a.x, b.x) : Mathf.Max(a.y, b.y);
                if (Math.Abs(edgeLine - line) > 0.011f || lo > start + 0.011f ||
                    hi < end - 0.011f)
                    continue;
                var direction = b - a;
                var candidate = PlanNormalize(new Vector2(direction.y, -direction.x));
                var mid = alongX
                    ? new Vector2((start + end) * 0.5f, line)
                    : new Vector2(line, (start + end) * 0.5f);
                if (PlanPointInPolygon(outline, mid + candidate * 0.1f))
                    candidate = -candidate;
                if (hi - lo <= best)
                    continue;
                best = hi - lo;
                normal = candidate;
            }

            return best > 0f;
        }
    }
}
#endif
