#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool TryBuildRoofTrims(LayoutPlan plan, out string error)
        {
            error = null;
            var valleys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var roof in plan.Roofs)
            {
                if (!roof.Built)
                    continue;
                if (TryTrimsForRoof(plan, roof, valleys, out var reason))
                    continue;
                roof.Built = false;
                roof.FailReason = reason;
                plan.ShellPieces.RemoveAll(piece =>
                    piece.Group.StartsWith("Roofs/" + roof.Id + "/", StringComparison.Ordinal));
                plan.NotPlacedRoofs.RemoveAll(item =>
                    item.StartsWith("roof " + roof.Id + ":", StringComparison.Ordinal));
                plan.NotPlacedRoofs.Add("roof " + roof.Id + ": " + reason);
            }

            AddSeamCaps(plan);
            return true;
        }

        /// <summary>
        ///     A shared high edge is a ridge; a high edge meeting a low edge at a slope change is
        ///     a knuckle. The cap belongs to the lower-indexed roof so the pair places it once.
        /// </summary>
        private static void AddSeamCaps(LayoutPlan plan)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var first = 0; first < plan.Roofs.Count; first++)
            {
                var roof = plan.Roofs[first];
                if (!roof.Built)
                    continue;
                foreach (var high in roof.Ridges)
                {
                    if (high.Role != "high_eave")
                        continue;
                    for (var second = first + 1; second < plan.Roofs.Count; second++)
                        AddSeamsWith(plan, roof, plan.Roofs[second], high, seen);
                }
            }
        }

        private static void AddSeamsWith(
            LayoutPlan plan, LayoutRoof first, LayoutRoof second, LayoutRoofLine high,
            HashSet<string> seen)
        {
            if (!second.Built)
                return;
            foreach (var other in second.Ridges)
            {
                if (other.Role != "high_eave" && other.Role != "low_eave")
                    continue;
                if (!RoofLineSame(high, other))
                    continue;
                if (other.Role == "low_eave" && Math.Abs(first.Slope - second.Slope) < 1e-6f)
                    continue;
                if (!seen.Add(RoofLineKey(high)))
                    continue;
                var placements = new List<LayoutKitPlacement>();
                if (other.Role == "high_eave")
                    AddTrimRun(plan, first, placements, "SeamRidges", "ridge_cap", "RidgeCap",
                        high, false);
                else
                    AddTrimRun(plan, first, placements, "SeamKnuckles", "knuckle_cap",
                        "KnuckleCap", high, true);
                plan.ShellPieces.AddRange(placements);
            }
        }

        private static bool RoofLineSame(LayoutRoofLine a, LayoutRoofLine b) =>
            (a.A - b.A).sqrMagnitude < 1e-8f && (a.B - b.B).sqrMagnitude < 1e-8f ||
            (a.A - b.B).sqrMagnitude < 1e-8f && (a.B - b.A).sqrMagnitude < 1e-8f;

        private static bool TryTrimsForRoof(
            LayoutPlan plan, LayoutRoof roof, HashSet<string> valleys,
            out string reason)
        {
            reason = null;
            var placements = new List<LayoutKitPlacement>();
            foreach (var line in roof.Ridges)
                if (roof.Shape != "skillion" ||
                    line.Role != "low_eave" && line.Role != "high_eave")
                    AddTrimRun(plan, roof, placements, "Ridges", "ridge_cap", "RidgeCap",
                        line, false);
            foreach (var line in roof.Hips)
                AddTrimRun(plan, roof, placements, "Hips", "hip_cap", "HipCap", line, true);
            foreach (var line in roof.Valleys)
            {
                var key = RoofLineKey(line);
                if (!valleys.Add(key))
                    continue;
                AddTrimRun(plan, roof, placements, "Valleys", "valley", "Valley", line, true);
            }

            foreach (var line in roof.EaveEdges)
                AddTrimRun(plan, roof, placements, "Eaves", "fascia", "Fascia", line, false);
            foreach (var line in roof.BargeEdges)
                AddTrimRun(plan, roof, placements, "Barges", "barge", "Barge", line, true);
            foreach (var line in roof.MeetsWall)
                AddTrimRun(plan, roof, placements, "Flashing", "flashing", "Flashing", line, false);
            if (!TryAddGableInfill(plan, roof, placements, out reason))
                return false;
            foreach (var placement in placements)
                plan.ShellPieces.Add(placement);
            return true;
        }

        private static void AddTrimRun(
            LayoutPlan plan, LayoutRoof roof, List<LayoutKitPlacement> placements, string group,
            string prefix, string label, LayoutRoofLine line, bool withPitch)
        {
            var delta = line.B - line.A;
            var length = delta.magnitude;
            if (length < 0.005f)
                return;
            var direction = delta / length;
            var rotation = RoofRotationAlong(direction);
            var smallest = plan.TrimLengths[plan.TrimLengths.Length - 1];
            if (length < smallest)
            {
                var overhang = (smallest - length) * 0.5f;
                if (overhang <= plan.TrimMinPiece)
                {
                    AddTrimPiece(plan, roof, placements, group, prefix, label, withPitch,
                        line.A, direction, rotation, -overhang, smallest);
                    return;
                }

                Debug.LogWarning("[ModularSingleLevelHouseGeneratorTool] trim " + group + " on roof " +
                                 roof.Id + " is " + F(length) + " m, too short to centre a " +
                                 F(smallest) + " m piece within " + F(plan.TrimMinPiece) +
                                 " m; keeping the short piece");
                AddTrimPiece(plan, roof, placements, group, prefix, label, withPitch,
                    line.A, direction, rotation, 0f, length);
                return;
            }

            var cursor = 0f;
            foreach (var size in plan.TrimLengths)
            {
                while (length - cursor >= size - 0.005f)
                {
                    AddTrimPiece(plan, roof, placements, group, prefix, label, withPitch,
                        line.A, direction, rotation, cursor, size);
                    cursor += size;
                }
            }

            // A sub-smallest remainder snaps to the smallest standard piece, flush with the end.
            if (length - cursor > 0.005f)
                AddTrimPiece(plan, roof, placements, group, prefix, label, withPitch,
                    line.A, direction, rotation, length - smallest, smallest);
        }

        private static void AddTrimPiece(
            LayoutPlan plan, LayoutRoof roof, List<LayoutKitPlacement> placements, string group,
            string prefix, string label, bool withPitch, Vector3 start, Vector3 direction,
            Quaternion rotation, float offset, float length)
        {
            var key = prefix + "_l" + LayoutCm(length);
            if (withPitch)
                key += "_p" + RoofPitchKey(roof);
            var middle = start + direction * (offset + length * 0.5f);
            placements.Add(new LayoutKitPlacement
            {
                Group = "Roofs/" + roof.Id + "/Trims/" + group,
                Key = key,
                Name = label + "_" + key + "_" + F(middle.x) + "_" + F(middle.z),
                Position = new Vector3(middle.x, middle.y + plan.FoundationTop, middle.z),
                Rotation = rotation
            });
        }

        private static string RoofLineKey(LayoutRoofLine line)
        {
            var a = RoofPointKey(line.A);
            var b = RoofPointKey(line.B);
            return string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
        }

        private static string RoofPointKey(Vector3 point) =>
            Mathf.RoundToInt(point.x * 1000f) + "," + Mathf.RoundToInt(point.y * 1000f) + "," +
            Mathf.RoundToInt(point.z * 1000f);

        private static Quaternion RoofRotationAlong(Vector3 direction)
        {
            var unit = direction.normalized;
            if (unit.x > 0.999999f)
                return Quaternion.identity;
            if (unit.x < -0.999999f)
                return Quaternion.AngleAxis(180f, Vector3.up);
            var axis = Vector3.Cross(Vector3.right, unit).normalized;
            var angle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(Vector3.right, unit), -1f, 1f)) *
                        Mathf.Rad2Deg;
            return Quaternion.AngleAxis(angle, axis);
        }

        private static Quaternion RoofYawAlong(Vector2 direction)
        {
            var unit = PlanNormalize(direction);
            return Quaternion.Euler(0f, Mathf.Atan2(-unit.y, unit.x) * Mathf.Rad2Deg, 0f);
        }

        private static bool TryAddGableInfill(
            LayoutPlan plan, LayoutRoof roof, List<LayoutKitPlacement> placements, out string reason)
        {
            reason = null;
            for (var index = 0; index < roof.GableWalls.Count; index++)
            {
                var wall = roof.GableWalls[index];
                var spans = GableWallSpans(roof, wall[0], wall[1]);
                foreach (var span in spans)
                    AddGableSpan(plan, roof, index, span.Low, span.High, placements);
            }

            return true;
        }

        private readonly struct GableSpan
        {
            internal readonly Vector2 Low;
            internal readonly Vector2 High;

            internal GableSpan(Vector2 low, Vector2 high)
            {
                Low = low;
                High = high;
            }
        }

        private static List<GableSpan> GableWallSpans(LayoutRoof roof, Vector2 a, Vector2 b)
        {
            var spans = new List<GableSpan>();
            var ha = RoofSurfaceHeight(roof, a);
            var hb = RoofSurfaceHeight(roof, b);
            if (roof.Shape == "gable" && roof.Ridges.Count > 0 &&
                TryRidgeCrossing(roof.Ridges[0], a, b, out var crossing) &&
                PlanDistance(a, crossing) > 1e-4f && PlanDistance(b, crossing) > 1e-4f)
            {
                AddOrderedSpan(spans, a, crossing, ha, RoofSurfaceHeight(roof, crossing));
                AddOrderedSpan(spans, crossing, b, RoofSurfaceHeight(roof, crossing), hb);
                return spans;
            }

            AddOrderedSpan(spans, a, b, ha, hb);
            return spans;
        }

        private static void AddOrderedSpan(
            List<GableSpan> spans, Vector2 a, Vector2 b, float ha, float hb)
        {
            if (Math.Abs(ha - hb) < 1e-4f)
                return;
            spans.Add(ha <= hb ? new GableSpan(a, b) : new GableSpan(b, a));
        }

        private static bool TryRidgeCrossing(
            LayoutRoofLine ridge, Vector2 a, Vector2 b, out Vector2 crossing)
        {
            crossing = a;
            var ra = new Vector2(ridge.A.x, ridge.A.z);
            var rb = new Vector2(ridge.B.x, ridge.B.z);
            var rd = rb - ra;
            var sd = b - a;
            var den = PlanCross(sd, rd);
            if (Math.Abs(den) < 1e-9f)
                return false;
            var t = PlanCross(ra - a, rd) / den;
            if (t <= 1e-4f || t >= 1f - 1e-4f)
                return false;
            crossing = a + sd * t;
            return true;
        }

        private static void AddGableSpan(
            LayoutPlan plan, LayoutRoof roof, int wallIndex, Vector2 low, Vector2 high,
            List<LayoutKitPlacement> placements)
        {
            var delta = high - low;
            var length = delta.magnitude;
            if (length < 0.005f)
                return;
            var direction = delta / length;
            var rotation = RoofYawAlong(direction);
            var lowRise = RoofSurfaceHeight(roof, low) - roof.EaveY;
            var highRise = RoofSurfaceHeight(roof, high) - roof.EaveY;
            if (highRise - lowRise < 0.005f)
                return;

            // The slab hangs below its top face; its underside is lower by the vertical
            // thickness of the pitched slab, so the infill top follows that line.
            var slope = (highRise - lowRise) / length;
            var drop = plan.RoofThickness * Mathf.Sqrt(1f + slope * slope);
            var sunkenLow = lowRise - drop;
            var sunkenHigh = highRise - drop;
            if (sunkenHigh <= 0f)
                return;
            // Where the underside drops below the wall top, the profile starts there.
            var shift = sunkenLow < 0f ? -sunkenLow * length / (sunkenHigh - sunkenLow) : 0f;
            var width = length - shift;
            var key = "gable_infill_w" + LayoutCm(width) + "_h" + LayoutCm(sunkenHigh);
            var profile = new List<Vector2>
            {
                new(0f, 0f), new(width, 0f), new(width, sunkenHigh)
            };
            if (sunkenLow >= 0f)
                profile.Add(new Vector2(0f, sunkenLow));
            var origin = low + direction * shift;
            placements.Add(new LayoutKitPlacement
            {
                Group = "Roofs/" + roof.Id + "/GableWalls/" + wallIndex,
                Key = key,
                Name = "GableInfill_" + key + "_" + F(origin.x) + "_" + F(origin.y),
                Position = new Vector3(origin.x, roof.EaveY + plan.FoundationTop, origin.y),
                Rotation = rotation,
                HasBox = true,
                BoxSize = new Vector3(width, sunkenHigh, 0.1f),
                BoxPivot = new Vector3(0f, 0f, 0.05f),
                Profile = profile
            });
        }
    }
}
#endif
