#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        // Roof layout path. Plan coordinates are metres on X/Z; Vector2.x is plan x and
        // Vector2.y is plan z. Layout heights are raised by FoundationTop only when placed.

        internal sealed class LayoutRoof
        {
            internal string Id;
            internal string Shape;
            internal float EaveY;
            internal float Overhang;
            internal float Slope;
            internal int PitchRise;
            internal int PitchRun;
            internal readonly List<Vector2> Outline = new();
            internal readonly List<LayoutRoofEave> Eaves = new();
            internal readonly List<LayoutRoofLine> Ridges = new();
            internal readonly List<LayoutRoofLine> Hips = new();
            internal readonly List<LayoutRoofLine> Valleys = new();
            internal readonly List<LayoutRoofLine> EaveEdges = new();
            internal readonly List<LayoutRoofLine> BargeEdges = new();
            internal readonly List<LayoutRoofLine> MeetsWall = new();
            internal readonly List<Vector2[]> GableWalls = new();
            internal readonly List<LayoutRoofPlane> Planes = new();
            internal List<Vector2> Expanded;
            internal bool RaiseWalls;
            internal LayoutParapet Parapet;
            internal LayoutLevel LevelBelow;
            internal float WallTop;
            internal bool[] DeckInsetEdges;
            internal bool Built;
            internal string FailReason;
            internal float WorstDelta;
            internal Vector3 WorstPoint;
        }

        internal sealed class LayoutRoofEave
        {
            internal Vector2 A;
            internal Vector2 B;
            internal float Overhang;
            internal string Role;
        }

        internal sealed class LayoutRoofLine
        {
            internal Vector3 A;
            internal Vector3 B;
            internal string Role;
        }

        internal sealed class LayoutRoofPlane
        {
            internal Vector2 Gradient;
            internal float Offset;
            internal Vector2 EaveDir;

            internal float Height(Vector2 p) => Offset + Gradient.x * p.x + Gradient.y * p.y;
        }

        private static bool TryBuildLayoutRoofs(LayoutPlan plan, out string error)
        {
            error = null;
            var raw = plan.Document.Roofs;
            for (var i = 0; i < raw.Count; i++)
            {
                LayoutRoof roof;
                try
                {
                    roof = ReadLayoutRoof(raw[i], i, plan.Grid);
                }
                catch (LayoutException ex)
                {
                    error = ex.Field + ": " + ex.Message;
                    return false;
                }

                if (!TryBuildRoofPlanes(roof, out var reason))
                {
                    roof.Built = false;
                    roof.FailReason = reason;
                }
                else if (!TryBuildExpandedRoof(roof, out reason))
                {
                    roof.Built = false;
                    roof.FailReason = reason;
                }
                else if (!TryCheckRoofSurface(roof, out reason))
                {
                    roof.Built = false;
                    roof.FailReason = reason;
                }
                else
                {
                    roof.Built = true;
                }

                plan.Roofs.Add(roof);
                if (!roof.Built)
                    plan.NotPlacedRoofs.Add("roof " + roof.Id + ": " + roof.FailReason);
            }

            if (plan.Roofs.Count == 0)
                return true;
            if (!TryResolveRoofExtensions(plan, out error))
                return false;
            RebuildInsetRoofDecks(plan);
            if (!TryBuildRoofPanels(plan, out error))
                return false;
            if (!TryBuildRoofTrims(plan, out error))
                return false;
            BuildRoofExtensions(plan);
            return true;
        }

        private static void RebuildInsetRoofDecks(LayoutPlan plan)
        {
            foreach (var roof in plan.Roofs)
            {
                if (!roof.Built || roof.DeckInsetEdges == null)
                    continue;
                if (TryBuildExpandedRoof(plan, roof, out var reason))
                    continue;
                roof.Built = false;
                roof.FailReason = reason;
                plan.NotPlacedRoofs.RemoveAll(item =>
                    item.StartsWith("roof " + roof.Id + ":", StringComparison.Ordinal));
                plan.NotPlacedRoofs.Add("roof " + roof.Id + ": " + reason);
            }
        }


        private static bool TryBuildRoofPlanes(LayoutRoof roof, out string reason)
        {
            reason = null;
            roof.Planes.Clear();
            switch (roof.Shape)
            {
                case "hip":
                    return TryBuildHipPlanes(roof, out reason);
                case "gable":
                    return TryBuildGablePlanes(roof, out reason);
                default:
                    return TryBuildSkillionPlane(roof, out reason);
            }
        }

        private static bool TryBuildHipPlanes(LayoutRoof roof, out string reason)
        {
            reason = null;
            var eaves = roof.Eaves.Count > 0 ? roof.Eaves : OutlineEaves(roof);
            var ccw = RoofSignedArea(roof.Outline) > 0f;
            foreach (var eave in eaves)
            {
                if (string.Equals(eave.Role, "gable_end", StringComparison.Ordinal))
                    continue;
                var direction = eave.B - eave.A;
                if (direction.sqrMagnitude < 1e-10f)
                    continue;
                var inward = PlanNormalize(new Vector2(direction.y, -direction.x)) * (ccw ? 1f : -1f);
                var mid = (eave.A + eave.B) * 0.5f;
                if (!PlanPointInPolygon(roof.Outline, mid + inward * 0.1f))
                    inward = -inward;
                roof.Planes.Add(new LayoutRoofPlane
                {
                    Gradient = inward * roof.Slope,
                    Offset = roof.EaveY - PlanDot(inward, eave.A) * roof.Slope,
                    EaveDir = PlanNormalize(direction)
                });
            }

            if (roof.Planes.Count > 0)
                return true;
            reason = "hip has no usable eave";
            return false;
        }

        private static List<LayoutRoofEave> OutlineEaves(LayoutRoof roof)
        {
            var eaves = new List<LayoutRoofEave>();
            for (var i = 0; i < roof.Outline.Count; i++)
                eaves.Add(new LayoutRoofEave
                {
                    A = roof.Outline[i],
                    B = roof.Outline[(i + 1) % roof.Outline.Count],
                    Overhang = roof.Overhang
                });
            return eaves;
        }

        private static bool TryBuildGablePlanes(LayoutRoof roof, out string reason)
        {
            reason = null;
            if (roof.Ridges.Count == 0)
            {
                reason = "gable has no ridge";
                return false;
            }

            var ridge = roof.Ridges[0];
            var direction = new Vector2(ridge.B.x - ridge.A.x, ridge.B.z - ridge.A.z);
            if (direction.sqrMagnitude < 1e-10f)
            {
                reason = "gable ridge has no plan length";
                return false;
            }

            var unit = PlanNormalize(direction);
            var normal = new Vector2(unit.y, -unit.x);
            var origin = new Vector2(ridge.A.x, ridge.A.z);
            var ridgeY = (ridge.A.y + ridge.B.y) * 0.5f;
            roof.Planes.Add(new LayoutRoofPlane
            {
                Gradient = normal * -roof.Slope,
                Offset = ridgeY + PlanDot(normal, origin) * roof.Slope,
                EaveDir = unit
            });
            roof.Planes.Add(new LayoutRoofPlane
            {
                Gradient = normal * roof.Slope,
                Offset = ridgeY - PlanDot(normal, origin) * roof.Slope,
                EaveDir = unit
            });
            return true;
        }

        private static bool TryBuildSkillionPlane(LayoutRoof roof, out string reason)
        {
            reason = null;
            LayoutRoofLine low = null;
            LayoutRoofLine high = null;
            foreach (var line in roof.Ridges)
            {
                if (line.Role == "low_eave" && low == null)
                    low = line;
                else if (line.Role == "high_eave" && high == null)
                    high = line;
            }

            if (low == null || high == null)
            {
                reason = "skillion needs a high_eave and a low_eave ridge entry";
                return false;
            }

            var direction = new Vector2(low.B.x - low.A.x, low.B.z - low.A.z);
            if (direction.sqrMagnitude < 1e-10f)
            {
                reason = "skillion low eave has no plan length";
                return false;
            }

            var unit = PlanNormalize(direction);
            var normal = new Vector2(unit.y, -unit.x);
            var lowMid = new Vector2((low.A.x + low.B.x) * 0.5f, (low.A.z + low.B.z) * 0.5f);
            var highMid = new Vector2((high.A.x + high.B.x) * 0.5f, (high.A.z + high.B.z) * 0.5f);
            if (PlanDot(normal, highMid - lowMid) < 0f)
                normal = -normal;
            var den = PlanDot(normal, highMid - lowMid);
            if (Math.Abs(den) < 1e-6f)
            {
                reason = "skillion high and low eaves are not separated across the slope";
                return false;
            }

            var lowY = (low.A.y + low.B.y) * 0.5f;
            var highY = (high.A.y + high.B.y) * 0.5f;
            var gradient = normal * ((highY - lowY) / den);
            roof.Planes.Add(new LayoutRoofPlane
            {
                Gradient = gradient,
                Offset = lowY - PlanDot(gradient, lowMid),
                EaveDir = unit
            });
            return true;
        }

        private static float RoofSurfaceHeight(LayoutRoof roof, Vector2 point)
        {
            var height = float.MaxValue;
            foreach (var plane in roof.Planes)
                height = Mathf.Min(height, plane.Height(point));
            return height;
        }

        private static bool TryCheckRoofSurface(LayoutRoof roof, out string reason)
        {
            reason = null;
            var worst = 0f;
            var worstPoint = Vector3.zero;
            CheckRoofLines(roof, roof.Ridges, ref worst, ref worstPoint);
            CheckRoofLines(roof, roof.Hips, ref worst, ref worstPoint);
            CheckRoofLines(roof, roof.Valleys, ref worst, ref worstPoint);
            CheckRoofLines(roof, roof.EaveEdges, ref worst, ref worstPoint);
            CheckRoofLines(roof, roof.BargeEdges, ref worst, ref worstPoint);
            roof.WorstDelta = worst;
            roof.WorstPoint = worstPoint;
            if (worst <= 0.01f)
                return true;
            reason = "surface delta " + worst.ToString("0.0000") + " m at (" +
                     worstPoint.x.ToString("0.###") + ", " + worstPoint.y.ToString("0.###") + ", " +
                     worstPoint.z.ToString("0.###") + ")";
            return false;
        }

        private static void CheckRoofLines(
            LayoutRoof roof, List<LayoutRoofLine> lines, ref float worst, ref Vector3 worstPoint)
        {
            foreach (var line in lines)
            {
                CheckRoofPoint(roof, line.A, ref worst, ref worstPoint);
                CheckRoofPoint(roof, line.B, ref worst, ref worstPoint);
                CheckRoofPoint(roof, (line.A + line.B) * 0.5f, ref worst, ref worstPoint);
            }
        }

        private static void CheckRoofPoint(
            LayoutRoof roof, Vector3 point, ref float worst, ref Vector3 worstPoint)
        {
            var delta = Math.Abs(RoofSurfaceHeight(roof, new Vector2(point.x, point.z)) - point.y);
            if (delta <= worst)
                return;
            worst = delta;
            worstPoint = point;
        }

        private static bool TryBuildExpandedRoof(LayoutRoof roof, out string reason) =>
            TryBuildExpandedRoof(null, roof, out reason);

        private static bool TryBuildExpandedRoof(LayoutPlan plan, LayoutRoof roof, out string reason)
        {
            reason = null;
            var count = roof.Outline.Count;
            var ccw = RoofSignedArea(roof.Outline) > 0f;
            var lines = new List<(Vector2 Point, Vector2 Direction)>(count);
            for (var i = 0; i < count; i++)
            {
                var a = roof.Outline[i];
                var b = roof.Outline[(i + 1) % count];
                var direction = b - a;
                if (direction.sqrMagnitude < 1e-10f)
                    continue;
                var outward = PlanNormalize(new Vector2(direction.y, -direction.x));
                if (!ccw)
                    outward = -outward;
                var offset = RoofEdgeOffset(roof, a, b, direction);
                if (roof.DeckInsetEdges != null && i < roof.DeckInsetEdges.Length &&
                    roof.DeckInsetEdges[i])
                    offset -= WallThickness * 0.5f;
                lines.Add((a + outward * offset, direction));
            }

            if (lines.Count < 3)
            {
                reason = "outline has fewer than 3 usable edges";
                return false;
            }

            roof.Expanded = new List<Vector2>(lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                var current = lines[i];
                var next = lines[(i + 1) % lines.Count];
                if (!PlanLineIntersect(current.Point, current.Direction, next.Point,
                        next.Direction, out var point))
                    point = current.Point;
                roof.Expanded.Add(point);
            }

            if (Math.Abs(RoofSignedArea(roof.Expanded)) < 1e-4f)
            {
                reason = "expanded outline has no area";
                return false;
            }

            return true;
        }

        private static float RoofEdgeOffset(
            LayoutRoof roof, Vector2 a, Vector2 b, Vector2 direction)
        {
            foreach (var eave in roof.Eaves)
                if ((PlanSame(eave.A, a) && PlanSame(eave.B, b)) ||
                    (PlanSame(eave.A, b) && PlanSame(eave.B, a)))
                    return eave.Overhang;
            if (roof.Eaves.Count == 0)
                return roof.Overhang;
            if (roof.Shape != "gable" || roof.Ridges.Count == 0)
                return 0f;
            var ridge = roof.Ridges[0];
            var ridgeDirection = new Vector2(ridge.B.x - ridge.A.x, ridge.B.z - ridge.A.z);
            if (ridgeDirection.sqrMagnitude < 1e-10f)
                return 0f;
            var perpendicular = Math.Abs(PlanDot(PlanNormalize(direction),
                PlanNormalize(ridgeDirection)));
            return perpendicular < 0.2f ? roof.Overhang : 0f;
        }

        private static bool PlanSame(Vector2 a, Vector2 b) => PlanDistance(a, b) < 1e-4f;

        private static Vector2 PlanNormalize(Vector2 value)
        {
            var length = value.magnitude;
            return length < 1e-10f ? Vector2.zero : value / length;
        }

        private static float PlanDot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;

        private static float PlanCross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static float PlanDistance(Vector2 a, Vector2 b) => (a - b).magnitude;

        private static float RoofSignedArea(List<Vector2> polygon)
        {
            var sum = 0f;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                sum += a.x * b.y - b.x * a.y;
            }

            return sum * 0.5f;
        }

        private static bool PlanPointInPolygon(List<Vector2> polygon, Vector2 point)
        {
            var inside = false;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                if ((a.y > point.y) == (b.y > point.y))
                    continue;
                var x = a.x + (point.y - a.y) * (b.x - a.x) / (b.y - a.y);
                if (point.x < x)
                    inside = !inside;
            }

            return inside;
        }

        private static bool PlanLineIntersect(
            Vector2 a, Vector2 da, Vector2 b, Vector2 db, out Vector2 point)
        {
            var den = PlanCross(da, db);
            if (Math.Abs(den) < 1e-10f)
            {
                point = a;
                return false;
            }

            var t = PlanCross(b - a, db) / den;
            point = a + da * t;
            return true;
        }

        private static string RoofPitchKey(LayoutRoof roof) =>
            roof.PitchRise + "-" + roof.PitchRun;

        private static string RoofKeyLength(int centimetres) =>
            centimetres.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
#endif
