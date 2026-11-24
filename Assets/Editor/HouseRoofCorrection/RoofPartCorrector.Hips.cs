#if UNITY_EDITOR
// Hip cut mitering and hip-junction trim settling, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static bool SquareHipCut(RoofPart part)
        {
            if ((part.Family ?? "") != "roof_cut" || PitchRise(part) <= 1e-9) return false;
            var size = part.Box.Size;
            var pitch = part.Roof == null ? null : part.Roof.Pitch;
            if (pitch == null || pitch.Length == 0) pitch = new[] { 1.0, 1.0 };
            double rise = pitch[0], run = pitch[1];
            var slope = rise / run;
            var planRun = size[2] / Math.Sqrt(1.0 + slope * slope);
            // A 1:1 cut's plan triangle is 0.5 x 0.25, so its slab does not reach the
            // perpendicular panel; only the shallow 1:2 square cut needs the miter.
            return slope <= 0.5 + 1e-6 && planRun >= size[0] - 1e-6;
        }

        private static double PitchRatio(RoofPart part)
        {
            var pitch = part.Roof == null ? null : part.Roof.Pitch;
            if (pitch == null || pitch.Length == 0) pitch = new[] { 1.0, 1.0 };
            return pitch[0] / pitch[1];
        }

        private static void MitreHipCuts(List<RoofPart> parts)
        {
            var cuts = HipCutCandidates(parts);
            var boxes = new Dictionary<RoofPart, (double[] Lo, double[] Hi)>();
            var normals = new Dictionary<RoofPart, double[]>();
            foreach (var part in cuts)
            {
                boxes[part] = WorldBox(part);
                var rotation = QuatMatrix3(part.Rot);
                normals[part] = new[] { rotation[0][1], rotation[1][1], rotation[2][1] };
            }
            foreach (var part in cuts)
            {
                if (!MeetsCrossingHipCut(part, cuts, boxes, normals)) continue;
                RecessHipCut(part, cuts, boxes, normals);
            }
        }

        private static List<RoofPart> HipCutCandidates(List<RoofPart> parts)
        {
            var cuts = new List<RoofPart>();
            foreach (var part in parts)
                if ((part.Family ?? "") == "roof_cut" && PitchRise(part) > 1e-9) cuts.Add(part);
            return cuts;
        }

        private static bool MeetsCrossingHipCut(RoofPart part, List<RoofPart> cuts,
            Dictionary<RoofPart, (double[] Lo, double[] Hi)> boxes,
            Dictionary<RoofPart, double[]> normals)
        {
            foreach (var other in cuts)
                if (other != part && HipCutsCross(part, other, boxes, normals)) return true;
            return false;
        }

        private static bool HipCutsCross(RoofPart first, RoofPart second,
            Dictionary<RoofPart, (double[] Lo, double[] Hi)> boxes,
            Dictionary<RoofPart, double[]> normals)
        {
            var a = normals[first];
            var b = normals[second];
            var dot = a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            if (Math.Abs(dot) > 0.99) return false;
            return BoxesOverlap(boxes[first], boxes[second]);
        }

        private static void RecessHipCut(RoofPart part, List<RoofPart> cuts,
            Dictionary<RoofPart, (double[] Lo, double[] Hi)> boxes,
            Dictionary<RoofPart, double[]> normals)
        {
            var size = part.Box.Size;
            if (HasSteeperHipCut(part, cuts, boxes, normals))
            {
                Move(part, -2.0 * size[1]);
                return;
            }
            if (!SquareHipCut(part)) return;
            var row = QuatMatrix3(part.Rot);
            double upX = row[0][2], upZ = row[2][2];
            var drop = Math.Abs(upX) >= Math.Abs(upZ) ? size[1] : 2.0 * size[1];
            Move(part, -drop);
        }

        private static bool HasSteeperHipCut(RoofPart part, List<RoofPart> cuts,
            Dictionary<RoofPart, (double[] Lo, double[] Hi)> boxes,
            Dictionary<RoofPart, double[]> normals)
        {
            var ratio = PitchRatio(part);
            foreach (var other in cuts)
            {
                if (other == part) continue;
                if (!HipCutsCross(part, other, boxes, normals)) continue;
                if (PitchRatio(other) > ratio + 1e-6) return true;
            }
            return false;
        }

        private static void SettleHipTrims(List<RoofPart> parts)
        {
            var groups = RoofIdsByRef(parts);
            foreach (var part in parts)
            {
                if (!IsShortHipTrim(part)) continue;
                if (!HipTrimTouchesOther(part, parts, groups)) continue;
                PlanShift(part, -0.2, 0.0);
            }
        }

        private static Dictionary<RoofPart, string> RoofIdsByRef(List<RoofPart> parts)
        {
            var groups = new Dictionary<RoofPart, string>();
            foreach (var part in parts) groups[part] = RoofId(part);
            return groups;
        }

        private static bool IsShortHipTrim(RoofPart part)
        {
            if ((part.Family ?? "") != "roof_flashing") return false;
            return part.Box.Size[0] <= 0.5 + 1e-6;
        }

        private static bool HipTrimTouchesOther(RoofPart part, List<RoofPart> parts,
            Dictionary<RoofPart, string> groups)
        {
            var (boxLo, boxHi) = WorldBox(part);
            foreach (var other in parts)
            {
                if (other == part) continue;
                var family = other.Family ?? "";
                if (family != "roof_panel" && family != "roof_flashing") continue;
                if (groups[other] == groups[part]) continue;
                var (otherLo, otherHi) = WorldBox(other);
                if (BoxesOverlap((boxLo, boxHi), (otherLo, otherHi))) return true;
            }
            return false;
        }
    }
}
#endif
