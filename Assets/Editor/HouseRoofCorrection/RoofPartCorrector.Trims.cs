#if UNITY_EDITOR
// Trim nudging, post-move fault repair and flashing face seating, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static void SeparateTrims(
            List<RoofPart> parts, Dictionary<(string, string), GateRow> gate, bool faultsOnly)
        {
            var trims = new List<RoofPart>();
            foreach (var part in parts)
                if (IsTrim(part) && RoofId(part) != null) trims.Add(part);
            var boxes = new Dictionary<RoofPart, BuildingBox>();
            var building = new List<BuildingBox>();
            if (faultsOnly)
            {
                foreach (var other in parts) boxes[other] = MakeBuildingBox(other);
                foreach (var other in parts) building.Add(boxes[other]);
            }
            else
            {
                foreach (var other in parts)
                    if (RoofId(other) == null) building.Add(MakeBuildingBox(other));
                foreach (var other in parts)
                    if ((other.Family ?? "") == "roof_panel") building.Add(MakeBuildingBox(other));
            }
            if (faultsOnly)
            {
                RunTrimPasses(parts, trims, building, boxes, gate, "fault");
                return;
            }
            RunTrimPasses(parts, trims, building, boxes, gate, "panel");
            RunTrimPasses(parts, trims, building, boxes, gate, "trim");
        }

        private static void RunTrimPasses(
            List<RoofPart> parts, List<RoofPart> trims, List<BuildingBox> building,
            Dictionary<RoofPart, BuildingBox> boxes, Dictionary<(string, string), GateRow> gate,
            string kind)
        {
            for (var pass = 0; pass < 4; pass++)
            {
                var moved = false;
                foreach (var part in trims)
                {
                    var partners = TrimPartners(part, parts, boxes, gate, kind);
                    if (partners.Count == 0) continue;
                    var best = BestTrimNudge(part, partners);
                    if (best == null) continue;
                    var delta = new[] { 0.0, 0.0, 0.0 };
                    delta[best.Value.Axis] = best.Value.Shift;
                    if (Buries(part, delta, 1.0, building)) continue;
                    Shift(part, delta, 1.0);
                    boxes[part] = MakeBuildingBox(part);
                    moved = true;
                }
                if (!moved) break;
            }
        }

        private static List<RoofPart> TrimPartners(
            RoofPart part, List<RoofPart> parts, Dictionary<RoofPart, BuildingBox> boxes,
            Dictionary<(string, string), GateRow> gate, string kind)
        {
            var partners = new List<RoofPart>();
            foreach (var other in parts)
            {
                if (kind == "fault")
                {
                    if (other != part && IsFault(part, other, Terminals(boxes[other]), gate))
                        partners.Add(other);
                    continue;
                }
                if (other == part || RoofId(other) == null) continue;
                var otherFamily = other.Family ?? "";
                if (kind == "panel")
                {
                    if (otherFamily != "roof_panel") continue;
                }
                else
                {
                    if (!IsTrim(other) || otherFamily == (part.Family ?? "")) continue;
                    GateRow row;
                    if (gate.TryGetValue(SortedPair(part.Id ?? "", other.Id ?? ""), out row)
                        && row.Class == "by-design" && row.Depth >= 0.04) continue;
                }
                if (SatDepth(part, other) > 1e-6) partners.Add(other);
            }
            return partners;
        }

        private static (double Abs, int Axis, double Shift)? BestTrimNudge(
            RoofPart part, List<RoofPart> partners)
        {
            (double Abs, int Axis, double Shift)? best = null;
            for (var axis = 0; axis < 3; axis++)
            {
                var unit = new[] { axis == 0 ? 1.0 : 0.0, axis == 1 ? 1.0 : 0.0, axis == 2 ? 1.0 : 0.0 };
                var values = new List<double>();
                foreach (var other in partners) values.AddRange(Project(other, unit));
                var corners = Project(part, unit);
                var plus = MaxOf(values) - MinOf(corners) + 0.005;
                var minus = MaxOf(corners) - MinOf(values) + 0.005;
                foreach (var shift in new[] { plus, -minus })
                {
                    if (Math.Abs(shift) <= 1e-9 || Math.Abs(shift) > 0.6) continue;
                    if (best == null || Math.Abs(shift) < best.Value.Abs)
                        best = (Math.Abs(shift), axis, shift);
                }
            }
            return best;
        }

        private static bool IsTrim(RoofPart part)
        {
            var family = part.Family ?? "";
            return family.StartsWith("roof_", StringComparison.Ordinal)
                   && family != "roof_panel" && family != "roof_cut";
        }

        private static bool IsFault(
            RoofPart part, RoofPart other, (double[] Lo, double[] Hi) otherBox,
            Dictionary<(string, string), GateRow> gate)
        {
            var (lo, hi) = WorldBox(part);
            for (var i = 0; i < 3; i++)
                if (hi[i] <= otherBox.Lo[i] || otherBox.Hi[i] <= lo[i]) return false;
            if (gate.ContainsKey(SortedPair(part.Id ?? "", other.Id ?? ""))) return false;
            return SatDepth(part, other) > 0.002;
        }

        private static (double[] Lo, double[] Hi) Terminals(BuildingBox box)
        {
            return (box.Lo, box.Hi);
        }

        private static BuildingBox MakeBuildingBox(RoofPart part)
        {
            var (lo, hi) = WorldBox(part);
            return new BuildingBox { Part = part, Lo = lo, Hi = hi };
        }

        private static void FaceFlashings(List<RoofPart> parts, Dictionary<string, List<RoofPart>> groups)
        {
            var walls = new List<RoofPart>();
            foreach (var part in parts)
                if (ROOF_WALLS.Contains(part.Family ?? "")) walls.Add(part);
            foreach (var part in parts)
            {
                if (part.Family != "roof_flashing") continue;
                var roofId = RoofId(part);
                List<RoofPart> group = null;
                if (roofId != null) groups.TryGetValue(roofId, out group);
                var centre = PlanCentre(PitchedSurfaces(group ?? new List<RoofPart>()));
                if (centre == null) continue;
                foreach (var wall in walls)
                {
                    if (SatDepth(part, wall) <= 0.002) continue;
                    var normal = WallNormal(wall, centre);
                    var span = Project(wall, normal);
                    var own = Project(part, normal);
                    if (MinOf(own) < MinOf(span) - 1e-3 || MaxOf(own) > MaxOf(span) + 1e-3) continue;
                    Shift(part, normal, MaxOf(span) - MinOf(own) - FLASHING_EMBED);
                    break;
                }
            }
        }
    }
}
#endif
