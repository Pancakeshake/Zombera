#if UNITY_EDITOR
// Roof join trims: _roof_plan, _slide, _lift_new_panel_overlaps, _trim_roof_joins, _graze_lift.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private enum SlideResult { None, Moved, Outside }

        private static (double[] Lo, double[] Hi) RoofPlan(List<RoofPart> parts)
        {
            var lo = new[] { double.PositiveInfinity, double.PositiveInfinity };
            var hi = new[] { double.NegativeInfinity, double.NegativeInfinity };
            foreach (var part in parts)
            {
                var (low, high) = PlacedAabb(part, part.Box);
                lo[0] = Math.Min(lo[0], low[0]);
                lo[1] = Math.Min(lo[1], low[2]);
                hi[0] = Math.Max(hi[0], high[0]);
                hi[1] = Math.Max(hi[1], high[2]);
            }
            return (lo, hi);
        }

        private static List<RoofPart> TrimRoofJoins(List<RoofPart> parts)
        {
            var groups = GroupByRoof(parts);
            var slabs = PanelSlabs(groups);
            if (slabs.Count < 2) return new List<RoofPart>();
            var before = CloneParts(parts);
            var slid = new List<RoofPart>();
            var refused = new List<RoofPart>();
            var plans = new Dictionary<string, (double[] Lo, double[] Hi)>();
            var spans = new Dictionary<string, (double Lo, double Hi)>();
            var order = new List<string>();
            foreach (var pair in slabs)
            {
                plans[pair.Key] = RoofPlan(pair.Value);
                spans[pair.Key] = PanelSpan(pair.Value);
                order.Add(pair.Key);
            }
            var sorted = order.OrderBy(roofId =>
                (plans[roofId].Hi[0] - plans[roofId].Lo[0])
                * (plans[roofId].Hi[1] - plans[roofId].Lo[1])).ToList();
            for (var index = 0; index < sorted.Count; index++)
                for (var next = index + 1; next < sorted.Count; next++)
                    TrimPair(groups, plans, spans, sorted[index], sorted[next], slid, refused);
            var undone = LiftNewPanelOverlaps(parts, before, slid);
            undone.AddRange(refused);
            return undone;
        }

        private static Dictionary<string, List<RoofPart>> PanelSlabs(
            Dictionary<string, List<RoofPart>> groups)
        {
            var slabs = new Dictionary<string, List<RoofPart>>();
            foreach (var pair in groups)
            {
                var panels = new List<RoofPart>();
                foreach (var part in pair.Value)
                    if ((part.Family ?? "") == "roof_panel" && PitchRise(part) > 1e-9)
                        panels.Add(part);
                if (panels.Count > 0) slabs[pair.Key] = panels;
            }
            return slabs;
        }

        private static (double Lo, double Hi) PanelSpan(List<RoofPart> group)
        {
            var lo = double.PositiveInfinity;
            var hi = double.NegativeInfinity;
            foreach (var part in group)
            {
                var (low, high) = PlacedAabb(part, part.Box);
                lo = Math.Min(lo, low[1]);
                hi = Math.Max(hi, high[1]);
            }
            return (lo, hi);
        }

        private static void TrimPair(
            Dictionary<string, List<RoofPart>> groups,
            Dictionary<string, (double[] Lo, double[] Hi)> plans,
            Dictionary<string, (double Lo, double Hi)> spans,
            string small, string big, List<RoofPart> slid, List<RoofPart> refused)
        {
            var (smallLo, smallHi) = plans[small];
            var (bigLo, bigHi) = plans[big];
            if (smallHi[0] <= bigLo[0] || bigHi[0] <= smallLo[0]
                || smallHi[1] <= bigLo[1] || bigHi[1] <= smallLo[1])
                return;
            // A roof under a taller one meets its wall, not its panels.
            if (spans[small].Hi <= spans[big].Lo || spans[big].Hi <= spans[small].Lo)
                return;
            var overlapX = Math.Min(smallHi[0], bigHi[0]) - Math.Max(smallLo[0], bigLo[0]);
            var overlapZ = Math.Min(smallHi[1], bigHi[1]) - Math.Max(smallLo[1], bigLo[1]);
            if (Math.Min(overlapX, overlapZ) > ROOF_TRIM_MAX) return;
            foreach (var part in groups[small])
                TrimPart(part, smallLo, smallHi, bigLo, bigHi, groups[small], slid, refused);
        }

        private static bool PlanMisses(double[] low, double[] high, double[] bigLo, double[] bigHi)
        {
            if (high[0] <= bigLo[0] || bigHi[0] <= low[0]) return true;
            return high[2] <= bigLo[1] || bigHi[1] <= low[2];
        }

        private static void TrimPart(RoofPart part, double[] smallLo, double[] smallHi,
            double[] bigLo, double[] bigHi, List<RoofPart> group,
            List<RoofPart> slid, List<RoofPart> refused)
        {
            var family = part.Family ?? "";
            var panel = family == "roof_panel";
            if (!panel && !(ROOF_CAP.Contains(family) && !ROOF_VALLEY.Contains(family))) return;
            var (low, high) = PlacedAabb(part, part.Box);
            if (PlanMisses(low, high, bigLo, bigHi)) return;
            var axis = RoofAxis(part, out _, out _);
            if (axis == null) return;
            var a = axis.Value;
            var b0 = a == 0 ? bigLo[0] : bigLo[1];
            var b1 = a == 0 ? bigHi[0] : bigHi[1];
            if (Math.Min(high[a], b1) - Math.Max(low[a], b0) <= 1e-6) return;
            var ownLow = a == 0 ? smallLo[0] : smallLo[1];
            var ownHigh = a == 0 ? smallHi[0] : smallHi[1];
            var was = part.Clone();
            var moved = Slide(part, a, low, high, b0, b1, ownLow, ownHigh);
            if (moved == SlideResult.Moved && !panel && CapSlidOntoSibling(part, was, group))
            {
                part.CopyFrom(was);
                return;
            }
            if (moved == SlideResult.Outside) refused.Add(part);
            else if (moved == SlideResult.Moved) slid.Add(part);
        }

        private static bool CapSlidOntoSibling(RoofPart part, RoofPart was, List<RoofPart> group)
        {
            foreach (var other in group)
            {
                if (other == part) continue;
                if (other.Family != part.Family) continue;
                if (MaxPosDelta(part, other) <= 1e-4) continue;
                // A cap slid onto its sibling stays put; landing exactly on one is a hidden duplicate.
                if (SatDepth(part, other) > SatDepth(was, other) + 1e-6) return true;
            }
            return false;
        }

        private static double MaxPosDelta(RoofPart first, RoofPart second)
        {
            var delta = 0.0;
            for (var i = 0; i < 3; i++)
                delta = Math.Max(delta, Math.Abs(first.Pos[i] - second.Pos[i]));
            return delta;
        }

        private static SlideResult Slide(RoofPart part, int axis, double[] low, double[] high,
            double otherLow, double otherHigh, double ownLow, double ownHigh)
        {
            var shift = (low[axis] + high[axis]) * 0.5 < (otherLow + otherHigh) * 0.5
                ? otherLow - high[axis]
                : otherHigh - low[axis];
            // A panel deep in the other roof's plan would travel metres off its own walls; leave it.
            if (Math.Abs(shift) > ROOF_TRIM_MAX) return SlideResult.None;
            // Past its own roof's gable end the panel runs through that roof's barges.
            var outside = low[axis] + shift < ownLow - 1e-6
                          || high[axis] + shift > ownHigh + 1e-6;
            if (outside && (part.Family ?? "") == "roof_panel") return SlideResult.Outside;
            PlanShift(part, axis == 0 ? shift : 0.0, axis == 2 ? shift : 0.0);
            return SlideResult.Moved;
        }

        private static List<RoofPart> LiftNewPanelOverlaps(
            List<RoofPart> parts, List<RoofPart> before, List<RoofPart> slid)
        {
            var old = new Dictionary<string, RoofPart>();
            foreach (var part in before) old[part.Id] = part;
            var undone = new List<RoofPart>();
            for (var pass = 0; pass < 4; pass++)
            {
                var groups = GroupByRoof(parts);
                var moved = false;
                foreach (var part in slid)
                    if (LiftOnePanel(part, old, groups, undone)) moved = true;
                if (!moved) break;
            }
            return undone;
        }

        private static bool LiftOnePanel(RoofPart part, Dictionary<string, RoofPart> old,
            Dictionary<string, List<RoofPart>> groups, List<RoofPart> undone)
        {
            if ((part.Family ?? "") != "roof_panel") return false;
            var was = old[part.Id];
            var lift = 0.0;
            foreach (var other in groups[RoofId(part)])
            {
                if (other == part) continue;
                if ((other.Family ?? "") != "roof_panel") continue;
                if (SatDepth(part, other) <= 1e-6) continue;
                if (SatDepth(was, old[other.Id]) > 1e-6) continue;
                lift = Math.Max(lift, YOverlap(part, other) + ROOF_JOIN_GAP);
            }
            if (lift > ROOF_GRAZE_MAX)
            {
                // More than a graze: the slide put it through a whole slope, so undo the slide.
                part.CopyFrom(was);
                undone.Add(part);
                return false;
            }
            if (lift <= 0.0) return false;
            Move(part, lift);
            return true;
        }

        private static void GrazeLift(RoofPart part, List<RoofPart> parts)
        {
            var roof = RoofId(part);
            var others = new List<RoofPart>();
            foreach (var other in parts)
            {
                if (other == part) continue;
                if ((other.Family ?? "") != "roof_panel") continue;
                if (RoofId(other) == roof) continue;
                if (SatDepth(part, other) <= 1e-6) continue;
                others.Add(other);
            }
            if (others.Count == 0 || GrazeCrosses(part, others, ROOF_GRAZE_MAX)) return;
            var low = 0.0;
            var high = ROOF_GRAZE_MAX;
            for (var i = 0; i < 12; i++)
            {
                var mid = (low + high) * 0.5;
                if (GrazeCrosses(part, others, mid)) low = mid;
                else high = mid;
            }
            Move(part, high);
        }

        private static bool GrazeCrosses(RoofPart part, List<RoofPart> others, double lift)
        {
            var test = part.Clone();
            Move(test, lift);
            foreach (var other in others)
                if (SatDepth(test, other) > 1e-6) return true;
            return false;
        }
    }
}
#endif
