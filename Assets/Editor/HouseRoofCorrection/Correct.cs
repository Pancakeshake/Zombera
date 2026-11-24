#if UNITY_EDITOR
// Correct entry point: same step order as kit_place.correct_roof_parts.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        public static void Correct(List<RoofPart> parts)
        {
            if (parts == null) return;
            var templateY = new Dictionary<string, double>();
            foreach (var part in parts) templateY[part.Id] = part.Pos[1];
            var groups = GroupByRoof(parts);
            var supports = new List<RoofPart>();
            foreach (var part in parts)
                if (ROOF_SUPPORT.Contains(part.Family ?? "")) supports.Add(part);
            var table = SupportTable(supports);
            var gate = GateFromParts(parts);
            var covered = CoveredWalls(supports);
            var pitched = PitchedLifts(groups, supports, table, covered, gate);
            var tables = PlanHullTables(groups);
            var pitchedGroups = new Dictionary<string, List<RoofPart>>();
            foreach (var roofId in pitched.Keys) pitchedGroups[roofId] = groups[roofId];
            foreach (var cluster in JoinGroups(pitchedGroups, tables))
                LiftCluster(cluster, groups, pitched, parts);
            foreach (var roofId in pitched.Keys)
            {
                var cluster = new List<string> { roofId };
                SeparateWall(cluster, groups, supports);
                SeparateRidge(cluster, groups);
            }
            var gablesMoved = SetbackGables(GroupByRoof(CloneParts(parts)));
            var hipRoof = HasFamily(parts, "roof_hip");
            var undone = new List<RoofPart>();
            if (gablesMoved == 0 && !hipRoof) undone = TrimRoofJoins(parts);
            ApplyCrossingLifts(groups);
            foreach (var part in UniqueRefs(undone)) GrazeLift(part, parts);
            if (SetbackGables(groups) > 0)
            {
                SeparateTrims(parts, gate, false);
                DropRaisedWalls(parts, templateY);
            }
            if (gablesMoved == 0) SettleUpperWalls(parts, groups);
            if (hipRoof)
            {
                MitreHipCuts(parts);
                SettleHipTrims(parts);
            }
            FaceFlashings(parts, groups);
            SeparateTrims(parts, gate, true);
        }

        private static Dictionary<string, List<RoofPart>> GroupByRoof(List<RoofPart> parts)
        {
            var groups = new Dictionary<string, List<RoofPart>>();
            foreach (var part in parts)
            {
                var roofId = RoofId(part);
                if (roofId == null) continue;
                List<RoofPart> group;
                if (!groups.TryGetValue(roofId, out group))
                {
                    group = new List<RoofPart>();
                    groups[roofId] = group;
                }
                group.Add(part);
            }
            return groups;
        }

        private static List<RoofPart> CloneParts(List<RoofPart> parts)
        {
            var copy = new List<RoofPart>(parts.Count);
            foreach (var part in parts) copy.Add(part.Clone());
            return copy;
        }

        private static bool HasFamily(List<RoofPart> parts, string family)
        {
            foreach (var part in parts) if (part.Family == family) return true;
            return false;
        }

        private static List<RoofPart> UniqueRefs(List<RoofPart> parts)
        {
            var unique = new List<RoofPart>();
            foreach (var part in parts) if (!ContainsRef(unique, part)) unique.Add(part);
            return unique;
        }

        private static bool ContainsRef(List<RoofPart> parts, RoofPart target)
        {
            foreach (var part in parts) if (part == target) return true;
            return false;
        }

        private static Dictionary<string, double> PitchedLifts(
            Dictionary<string, List<RoofPart>> groups, List<RoofPart> supports,
            List<SupportInfo> table, HashSet<RoofPart> covered,
            Dictionary<(string, string), GateRow> gate)
        {
            var pitched = new Dictionary<string, double>();
            foreach (var pair in groups)
            {
                var surfaces = PitchedSurfaces(pair.Value);
                if (surfaces.Count == 0)
                {
                    var flatLift = FlatCutLift(pair.Value, supports, table, gate);
                    if (flatLift <= 0.0) continue;
                    foreach (var part in pair.Value)
                        if (ROOF_SURFACE.Contains(part.Family ?? "")) Move(part, flatLift);
                    continue;
                }
                var lift = 0.0;
                foreach (var surface in surfaces)
                    for (var i = 0; i < supports.Count; i++)
                    {
                        var support = supports[i];
                        var supportRoof = RoofId(support);
                        if (supportRoof != null && supportRoof != pair.Key) continue;
                        if (covered.Contains(support)) continue;
                        lift = Math.Max(lift, Penetration(surface, support, table[i]));
                    }
                if (lift > 0.0) lift += ROOF_CLEARANCE;
                pitched[pair.Key] = lift;
            }
            return pitched;
        }

        private static Dictionary<string, List<List<double[]>>> PlanHullTables(
            Dictionary<string, List<RoofPart>> groups)
        {
            var tables = new Dictionary<string, List<List<double[]>>>();
            foreach (var pair in groups)
            {
                var rows = new List<List<double[]>>();
                foreach (var part in pair.Value)
                    if (ROOF_SURFACE.Contains(part.Family ?? "") && PitchRise(part) > 1e-9)
                        rows.Add(PlanHull(part));
                tables[pair.Key] = rows;
            }
            return tables;
        }

        private static void LiftCluster(
            List<string> cluster, Dictionary<string, List<RoofPart>> groups,
            Dictionary<string, double> pitched, List<RoofPart> parts)
        {
            var lift = double.NegativeInfinity;
            foreach (var key in cluster) lift = Math.Max(lift, pitched[key]);
            if (lift <= 0.0) return;
            var surfaces = new List<RoofPart>();
            var trims = new List<RoofPart>();
            var caps = new List<RoofPart>();
            var raisedWalls = false;
            foreach (var key in cluster)
                foreach (var part in groups[key])
                {
                    var family = part.Family ?? "";
                    if (ROOF_SURFACE.Contains(family) && PitchRise(part) > 1e-9) surfaces.Add(part);
                    if (ROOF_CAP.Contains(family) || ROOF_BOARD.Contains(family)) trims.Add(part);
                    if (ROOF_CAP.Contains(family)) caps.Add(part);
                    if (ROOF_STRUCTURE.Contains(family) && !ROOF_SURFACE.Contains(family)) raisedWalls = true;
                }
            ApplyClusterShifts(cluster, groups, surfaces, lift, raisedWalls, parts);
            SeatValleyTrims(trims, caps, surfaces);
        }

        private static void ApplyClusterShifts(
            List<string> cluster, Dictionary<string, List<RoofPart>> groups,
            List<RoofPart> surfaces, double lift, bool raisedWalls, List<RoofPart> parts)
        {
            var shifts = new List<(RoofPart Part, double Shift)>();
            foreach (var key in cluster)
                foreach (var part in groups[key])
                {
                    var family = part.Family ?? "";
                    var pivot = part.Box.Pivot;
                    var pos = part.Pos;
                    if (ROOF_STRUCTURE.Contains(family))
                    {
                        shifts.Add((part, lift));
                    }
                    else if (family == "gable_infill" && raisedWalls)
                    {
                        shifts.Add((part, lift));
                    }
                    else if (family == "gable_infill")
                    {
                        var width = GableWidth(part, lift, parts);
                        GrowGable(part, lift, double.IsNaN(width) ? (double?)null : width);
                    }
                    else if (ROOF_VALLEY.Contains(family) || ROOF_BOARD.Contains(family)
                             || ROOF_MEET_EDGE.Contains(family))
                    {
                        shifts.Add((part, lift));
                    }
                    else if (ROOF_CAP.Contains(family))
                    {
                        var top = SurfaceTopAt(surfaces, pos[0], pos[2]);
                        if (double.IsNaN(top)) continue;
                        shifts.Add((part, top + lift + pivot[1] - pos[1]));
                    }
                }
            foreach (var shift in shifts) Move(shift.Part, shift.Shift);
        }

        private static void SeatValleyTrims(List<RoofPart> trims, List<RoofPart> caps, List<RoofPart> surfaces)
        {
            var seated = new List<RoofPart>();
            foreach (var part in trims)
            {
                if (!ROOF_VALLEY.Contains(part.Family ?? "")) continue;
                var hit = false;
                foreach (var surface in surfaces)
                    if (SatDepth(part, surface) > 1e-4) hit = true;
                if (!hit) continue;
                var gap = TrimGap(part, surfaces);
                if (gap <= ROOF_SEAT_TOL) continue;
                Move(part, gap + ROOF_CLEARANCE);
                seated.Add(part);
            }
            for (var pass = 0; pass < 4; pass++)
            {
                if (!SeatPass(seated, caps, surfaces)) break;
            }
        }

        private static bool SeatPass(List<RoofPart> seated, List<RoofPart> caps, List<RoofPart> surfaces)
        {
            var moved = false;
            foreach (var part in seated)
            {
                var family = part.Family ?? "";
                var targets = surfaces;
                if (ROOF_BOARD.Contains(family) || ROOF_VALLEY.Contains(family))
                {
                    targets = new List<RoofPart>(surfaces);
                    foreach (var cap in caps) if (cap != part) targets.Add(cap);
                }
                var depth = 0.0;
                foreach (var other in targets) depth = Math.Max(depth, SatDepth(part, other));
                if (depth <= ROOF_CLEARANCE) continue;
                Move(part, depth + ROOF_CLEARANCE);
                moved = true;
            }
            for (var i = 0; i < seated.Count; i++)
                for (var j = i + 1; j < seated.Count; j++)
                {
                    var part = seated[i];
                    var other = seated[j];
                    if (SatDepth(part, other) <= ROOF_CLEARANCE) continue;
                    Move(part, YOverlap(part, other) + ROOF_CLEARANCE);
                    moved = true;
                }
            return moved;
        }

        private static void ApplyCrossingLifts(Dictionary<string, List<RoofPart>> groups)
        {
            foreach (var pair in CrossingLifts(groups))
                foreach (var part in groups[pair.Key])
                    Move(part, pair.Value);
        }
    }
}
#endif
