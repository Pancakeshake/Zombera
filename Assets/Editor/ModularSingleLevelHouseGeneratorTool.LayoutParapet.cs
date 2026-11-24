#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal sealed class LayoutParapet
        {
            internal float Height;
            internal bool AllEdges;
            internal readonly List<(LayoutPoint A, LayoutPoint B)> Explicit = new();
            internal readonly List<LayoutRectEdge> Edges = new();
        }

        // The kit has no 0.5 m parapet cap, so caps keep the authored 3 m and 1 m lengths.
        private static readonly float[] ParapetCapLengths = { 3f, 1f };

        private static LayoutParapet ReadRoofParapet(object node, string field)
        {
            var map = LayoutObject(node, field);
            var parapet = new LayoutParapet { Height = LayoutFloat(map, "height", field) };
            if (parapet.Height <= 0f)
                throw new LayoutException(field + ".height", "must be positive");
            if (!map.TryGetValue("edges", out var edges) || edges == null)
            {
                parapet.AllEdges = true;
                return parapet;
            }

            if (edges is string text)
            {
                if (text != "all")
                    throw new LayoutException(field + ".edges", "must be \"all\" or an array of edges");
                parapet.AllEdges = true;
                return parapet;
            }

            if (edges is not List<object> list)
                throw new LayoutException(field + ".edges", "must be \"all\" or an array of edges");
            for (var i = 0; i < list.Count; i++)
            {
                var edgeField = field + ".edges[" + i + "]";
                if (list[i] is not List<object> pair || pair.Count != 2)
                    throw new LayoutException(edgeField, "must be [[x, z], [x, z]]");
                parapet.Explicit.Add((LayoutPointOf(pair[0], edgeField + "[0]"),
                    LayoutPointOf(pair[1], edgeField + "[1]")));
            }

            return parapet;
        }

        /// <summary>
        ///     Resolves the raised blocks and parapet edges once every roof is known, then marks the
        ///     outline edges whose deck stops at a wall face (parapet or raised wall) for the tiler.
        /// </summary>
        private static bool TryResolveRoofExtensions(LayoutPlan plan, out string error)
        {
            error = null;
            for (var i = 0; i < plan.Roofs.Count; i++)
            {
                var roof = plan.Roofs[i];
                if (roof.RaiseWalls &&
                    !TryResolveRaisedBlock(plan, roof, "roofs[" + i + "]", out error))
                    return false;
            }

            for (var i = 0; i < plan.Roofs.Count; i++)
                if (!TryResolveParapetEdges(plan, plan.Roofs[i], i, out error))
                    return false;
            return true;
        }

        private static bool TryResolveRaisedBlock(
            LayoutPlan plan, LayoutRoof roof, string field, out string error)
        {
            error = null;
            roof.LevelBelow = LayoutLevelBelow(plan, roof.Outline);
            if (roof.LevelBelow == null)
            {
                error = field + ".outline: does not lie inside the footprint of a level below";
                return false;
            }

            roof.WallTop = roof.LevelBelow.FloorY + plan.StoreyHeight;
            if (roof.EaveY <= roof.WallTop + 1e-4f)
            {
                error = field + ".eaveY: " + roof.EaveY + " is not above the storey wall top " +
                        roof.WallTop;
                return false;
            }

            foreach (var other in plan.Roofs)
            {
                if (other == roof || !RoofOutlinesOverlap(roof.Outline, other.Outline))
                    continue;
                error = field + ".outline: overlaps the outline of roof '" + other.Id + "'";
                return false;
            }

            return true;
        }

        private static LayoutLevel LayoutLevelBelow(LayoutPlan plan, List<Vector2> outline)
        {
            for (var i = plan.Document.Levels.Count - 1; i >= 0; i--)
                if (RoofOutlineInsideLevel(outline, plan.Document.Levels[i]))
                    return plan.Document.Levels[i];
            return null;
        }

        private static bool RoofOutlineInsideLevel(List<Vector2> outline, LayoutLevel level)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                for (var step = 0; step <= 4; step++)
                {
                    var t = step * 0.25f;
                    var x = a.x + (b.x - a.x) * t;
                    var z = a.y + (b.y - a.y) * t;
                    if (!PlanPointOnOutline(level.Outline, x, z) &&
                        !PointInPolygon(level.Outline, x, z))
                        return false;
                    if (InHole(level.Holes, x, z))
                        return false;
                }
            }

            return true;
        }

        private static bool RoofOutlinesOverlap(List<Vector2> first, List<Vector2> second)
        {
            for (var i = 0; i < first.Count; i++)
                if (StrictlyInside(second, first[i]))
                    return true;
            for (var i = 0; i < second.Count; i++)
                if (StrictlyInside(first, second[i]))
                    return true;
            for (var i = 0; i < first.Count; i++)
            for (var j = 0; j < second.Count; j++)
                if (RoofSegmentsCross(first[i], first[(i + 1) % first.Count],
                        second[j], second[(j + 1) % second.Count]))
                    return true;
            return false;
        }

        private static bool StrictlyInside(List<Vector2> outline, Vector2 point) =>
            !PlanPointOnOutline(outline, point.x, point.y) && PlanPointInPolygon(outline, point);

        private static bool RoofSegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var d1 = PlanCross(b - a, c - a);
            var d2 = PlanCross(b - a, d - a);
            var d3 = PlanCross(d - c, a - c);
            var d4 = PlanCross(d - c, b - c);
            return (d1 > 1e-6f && d2 < -1e-6f || d1 < -1e-6f && d2 > 1e-6f) &&
                   (d3 > 1e-6f && d4 < -1e-6f || d3 < -1e-6f && d4 > 1e-6f);
        }

        private static bool PlanPointOnOutline(List<LayoutPoint> outline, float x, float z)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                if (PointOnSegment(a.X, a.Z, b.X, b.Z, x, z))
                    return true;
            }

            return false;
        }

        private static bool PlanPointOnOutline(List<Vector2> outline, float x, float z)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                if (PointOnSegment(a.x, a.y, b.x, b.y, x, z))
                    return true;
            }

            return false;
        }

        private static bool PointOnSegment(float ax, float az, float bx, float bz, float x, float z)
        {
            if (Math.Abs(PlanCross(new Vector2(bx - ax, bz - az),
                    new Vector2(x - ax, z - az))) > 1e-4f)
                return false;
            return x >= Mathf.Min(ax, bx) - 1e-4f && x <= Mathf.Max(ax, bx) + 1e-4f &&
                   z >= Mathf.Min(az, bz) - 1e-4f && z <= Mathf.Max(az, bz) + 1e-4f;
        }

        private static bool TryResolveParapetEdges(
            LayoutPlan plan, LayoutRoof roof, int roofIndex, out string error)
        {
            error = null;
            var count = roof.Outline.Count;
            var inset = new bool[count];
            var explicitMatched = new bool[roof.Parapet != null ? roof.Parapet.Explicit.Count : 0];
            var field = "roofs[" + roofIndex + "].parapet";
            for (var i = 0; i < count; i++)
            {
                var a = roof.Outline[i];
                var b = roof.Outline[(i + 1) % count];
                var shared = RoofEdgeSharedWithRaised(plan, roof, a, b);
                if (roof.RaiseWalls || shared)
                    inset[i] = true;
                if (roof.Parapet == null)
                    continue;
                if (!IsParapetEdge(roof.Parapet, a, b, explicitMatched))
                    continue;
                var edgeField = ParapetEdgeField(field, roof.Parapet, a, b);
                if (roof.Parapet.AllEdges && shared)
                    continue;
                if (!IsAxisAlignedEdge(a, b))
                {
                    error = edgeField + ": only axis-aligned parapet edges are supported";
                    return false;
                }

                if (shared)
                {
                    error = edgeField + ": edge is shared with a raiseWalls roof";
                    return false;
                }

                var direction = b - a;
                if (RoofEdgeOffset(roof, a, b, direction) > 1e-4f)
                {
                    error = edgeField + ": overhang must be 0 on a parapet edge";
                    return false;
                }

                inset[i] = true;
                roof.Parapet.Edges.Add(LayoutRectEdgeOf(a, b));
            }

            for (var i = 0; i < explicitMatched.Length; i++)
            {
                if (explicitMatched[i])
                    continue;
                error = field + ".edges[" + i + "]: is not an outline edge";
                return false;
            }

            roof.DeckInsetEdges = AnyInset(inset) ? inset : null;
            return true;
        }

        private static bool IsParapetEdge(
            LayoutParapet parapet, Vector2 a, Vector2 b, bool[] matched)
        {
            if (parapet.AllEdges)
                return true;
            for (var i = 0; i < parapet.Explicit.Count; i++)
            {
                var edge = parapet.Explicit[i];
                if (SamePlanPoint(edge.A, a) && SamePlanPoint(edge.B, b) ||
                    SamePlanPoint(edge.A, b) && SamePlanPoint(edge.B, a))
                {
                    matched[i] = true;
                    return true;
                }
            }

            return false;
        }

        private static string ParapetEdgeField(
            string field, LayoutParapet parapet, Vector2 a, Vector2 b)
        {
            if (parapet.AllEdges)
                return field + ".edges";
            for (var i = 0; i < parapet.Explicit.Count; i++)
            {
                var edge = parapet.Explicit[i];
                if (SamePlanPoint(edge.A, a) && SamePlanPoint(edge.B, b) ||
                    SamePlanPoint(edge.A, b) && SamePlanPoint(edge.B, a))
                    return field + ".edges[" + i + "]";
            }

            return field + ".edges";
        }

        private static bool SamePlanPoint(LayoutPoint point, Vector2 value) =>
            Math.Abs(point.X - value.x) < 1e-4f && Math.Abs(point.Z - value.y) < 1e-4f;

        private static bool IsAxisAlignedEdge(Vector2 a, Vector2 b) =>
            Math.Abs(a.x - b.x) < 1e-5f || Math.Abs(a.y - b.y) < 1e-5f;

        private static LayoutRectEdge LayoutRectEdgeOf(Vector2 a, Vector2 b)
        {
            var alongX = Math.Abs(a.y - b.y) < 1e-5f;
            return new LayoutRectEdge(alongX ? "x" : "z", alongX ? a.y : a.x,
                alongX ? Mathf.Min(a.x, b.x) : Mathf.Min(a.y, b.y),
                alongX ? Mathf.Max(a.x, b.x) : Mathf.Max(a.y, b.y));
        }

        private static bool AnyInset(bool[] inset)
        {
            foreach (var value in inset)
                if (value)
                    return true;
            return false;
        }

        /// <summary>True when another raised roof's outline shares this lower-roof edge.</summary>
        private static bool RoofEdgeSharedWithRaised(
            LayoutPlan plan, LayoutRoof roof, Vector2 a, Vector2 b)
        {
            foreach (var other in plan.Roofs)
                if (other != roof && other.RaiseWalls && RoofOutlineSharesEdge(other.Outline, a, b))
                    return true;
            return false;
        }

        private static bool RoofOutlineSharesEdge(List<Vector2> outline, Vector2 a, Vector2 b)
        {
            for (var i = 0; i < outline.Count; i++)
            {
                var c = outline[i];
                var d = outline[(i + 1) % outline.Count];
                if (!CollinearOverlap(a, b, c, d))
                    continue;
                return true;
            }

            return false;
        }

        private static bool CollinearOverlap(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var direction = b - a;
            var length = direction.magnitude;
            if (length < 1e-6f || Math.Abs(PlanCross(direction / length, c - a)) > 1e-4f ||
                Math.Abs(PlanCross(direction / length, d - a)) > 1e-4f)
                return false;
            var unit = direction / length;
            var s0 = PlanDot(a, unit);
            var s1 = PlanDot(b, unit);
            var t0 = PlanDot(c, unit);
            var t1 = PlanDot(d, unit);
            return Mathf.Min(Mathf.Max(s0, s1), Mathf.Max(t0, t1)) >
                   Mathf.Max(Mathf.Min(s0, s1), Mathf.Min(t0, t1)) + 1e-4f;
        }

        private static void BuildRoofExtensions(LayoutPlan plan)
        {
            foreach (var roof in plan.Roofs)
            {
                if (!roof.Built)
                    continue;
                if (roof.RaiseWalls)
                    AddRaisedWalls(plan, roof);
                if (roof.Parapet != null)
                    AddParapet(plan, roof);
            }
        }

        private static void AddRaisedWalls(LayoutPlan plan, LayoutRoof roof)
        {
            var height = roof.EaveY - roof.WallTop;
            var bottom = plan.FoundationTop + roof.WallTop;
            var group = "Roofs/" + roof.Id + "/RaisedWalls";
            foreach (var edge in LayoutEdgesOf(roof.Outline))
                AddRoofWallRun(plan, group, "RaisedWall_" + roof.Id, "wall_ext", edge, bottom,
                    height);
        }

        private static void AddParapet(LayoutPlan plan, LayoutRoof roof)
        {
            var bottom = plan.FoundationTop + roof.EaveY;
            var group = "Roofs/" + roof.Id + "/Parapets";
            foreach (var edge in roof.Parapet.Edges)
            {
                AddRoofWallRun(plan, group, "Parapet_" + roof.Id, "parapet", edge, bottom,
                    roof.Parapet.Height);
                AddParapetCapRun(plan, group, roof, edge, bottom + roof.Parapet.Height);
            }
        }

        private static List<LayoutRectEdge> LayoutEdgesOf(List<Vector2> outline)
        {
            var edges = new List<LayoutRectEdge>(outline.Count);
            for (var i = 0; i < outline.Count; i++)
                edges.Add(LayoutRectEdgeOf(outline[i], outline[(i + 1) % outline.Count]));
            return edges;
        }

        private static void AddRoofWallRun(
            LayoutPlan plan, string group, string namePrefix, string prefix, LayoutRectEdge edge,
            float bottom, float height)
        {
            var heightCm = LayoutCm(height);
            var remaining = edge.End - edge.Start;
            var cursor = edge.Start;
            foreach (var size in plan.WallWidths)
            {
                while (remaining >= size - 0.005f)
                {
                    AddRoofWallPiece(plan, group, namePrefix, prefix, edge, cursor, size, bottom,
                        heightCm);
                    cursor += size;
                    remaining -= size;
                }
            }

            if (remaining > 0.005f)
                AddRoofWallPiece(plan, group, namePrefix, prefix, edge, cursor, remaining, bottom,
                    heightCm);
        }

        private static void AddRoofWallPiece(
            LayoutPlan plan, string group, string namePrefix, string prefix, LayoutRectEdge edge,
            float start, float width, float bottom, int heightCm)
        {
            var middle = start + width * 0.5f;
            var position = edge.Axis == "x"
                ? new Vector3(middle, bottom, edge.Line)
                : new Vector3(edge.Line, bottom, middle);
            AddLayoutPlacement(plan, group,
                prefix + "_w" + LayoutCm(width) + "_h" + heightCm,
                namePrefix + "_" + edge.Axis + "_" + F(edge.Line) + "_" + F(start),
                position, LayoutAxisRotation(edge.Axis));
        }

        private static void AddParapetCapRun(
            LayoutPlan plan, string group, LayoutRoof roof, LayoutRectEdge edge, float bottom)
        {
            var length = edge.End - edge.Start;
            if (length < 0.005f)
                return;
            var smallest = ParapetCapLengths[ParapetCapLengths.Length - 1];
            if (length < smallest)
            {
                var overhang = (smallest - length) * 0.5f;
                var offset = overhang <= plan.TrimMinPiece ? -overhang : 0f;
                AddParapetCapPiece(plan, group, roof, edge, bottom, offset,
                    overhang <= plan.TrimMinPiece ? smallest : length);
                return;
            }

            var cursor = 0f;
            foreach (var size in ParapetCapLengths)
            {
                while (length - cursor >= size - 0.005f)
                {
                    AddParapetCapPiece(plan, group, roof, edge, bottom, cursor, size);
                    cursor += size;
                }
            }

            if (length - cursor > 0.005f)
                AddParapetCapPiece(plan, group, roof, edge, bottom, length - smallest, smallest);
        }

        private static void AddParapetCapPiece(
            LayoutPlan plan, string group, LayoutRoof roof, LayoutRectEdge edge, float bottom,
            float offset, float length)
        {
            var middle = edge.Start + offset + length * 0.5f;
            var position = edge.Axis == "x"
                ? new Vector3(middle, bottom, edge.Line)
                : new Vector3(edge.Line, bottom, middle);
            AddLayoutPlacement(plan, group, "parapet_cap_l" + LayoutCm(length),
                "ParapetCap_" + roof.Id + "_" + edge.Axis + "_" + F(edge.Line) + "_" +
                F(edge.Start + offset),
                position, LayoutAxisRotation(edge.Axis));
        }
    }
}
#endif
