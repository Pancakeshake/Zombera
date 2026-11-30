// RoadMeshStreamBuilder.GuardrailEntrances.cs — Exact sub-segment guardrail & terminal clipping
// around paved residential/commercial property entrances, driveway mouths, and curb-cut flares so
// tapered guardrail end terminals always terminate cleanly on the grass verge outside the opening.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float ResDrivewayOffsetPastWallM = 2.25f;
        private const float ResDrivewayHalfWidthM = 1.55f;
        private const float DrivewayFlareClearMarginM = 1.65f; // >= 1.5m past concrete apron edge (clears curb flare wing too)
        private const float CommEntranceExtraAlongM = 4.10f;
        private const float MaxEntranceClipDropM = 1.35f;
        private const float MaxEntranceBldgDistM = 24.0f;
        private const float MinClippedTerminalSnapM = 0.65f;

        private static void EmitGuardrailRunsWithEntranceClearance(
            List<float> verts, RoadGeom g, bool isLeft, RoadSidePlan plan, SegEvalFlags[] segs,
            BuildingGuardGrid bldgGrid, WorldTerrainSampler terrain)
        {
            var n = g.Pts.Count;
            var rails = isLeft ? plan.RailL : plan.RailR;
            var bars = isLeft ? plan.BarL : plan.BarR;
            var inset = g.HasSidewalk ? (GuardrailBarrierStripM - GuardrailPostOffsetFromWalkM) : 0.12f;
            var lift = g.HasSidewalk ? GuardrailBarrierLipM : 0f;

            var k = 1;
            while (k < n)
            {
                if (segs[k].Skip || !rails[k]) { k++; continue; }
                var runStart = k;
                while (k < n && !segs[k].Skip && rails[k]) k++;
                var runLast = k - 1;

                var clips = bldgGrid != null
                    ? CollectEntranceClipIntervals(g, isLeft, bars, runStart, runLast, bldgGrid, terrain)
                    : null;
                if (clips == null || clips.Count == 0)
                {
                    EmitSingleGuardrailRun(verts, g, isLeft, bars, segs, runStart, runLast, inset, lift);
                    continue;
                }
                EmitEntranceClippedGuardrailRun(verts, g, isLeft, bars, segs, runStart, runLast, clips, inset, lift, terrain);
            }
        }

        private static List<(float A, float B)> CollectEntranceClipIntervals(
            RoadGeom g, bool isLeft, Vector2[] bars, int runFirstSeg, int runLastSeg,
            BuildingGuardGrid bldgGrid, WorldTerrainSampler terrain)
        {
            var seen = new HashSet<BuildingGuardEntry>();
            var clips = new List<(float A, float B)>(4);
            var runStartCum = g.Cum[runFirstSeg - 1];
            var runEndCum = g.Cum[runLastSeg];

            for (var k = runFirstSeg - 1; k <= runLastSeg; k++)
            {
                var p = bars[k];
                var gx = (int)MathF.Floor(p.x / BldgGuardCellM);
                var gz = (int)MathF.Floor(p.y / BldgGuardCellM);
                if (!bldgGrid.Cells.TryGetValue(BuildingGuardGrid.Key(gx, gz), out var list)) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    var b = list[i];
                    if (!seen.Add(b)) continue;
                    TryAddBuildingEntranceClips(g, isLeft, bars, b, bldgGrid, terrain, runStartCum, runEndCum, clips);
                }
            }
            if (clips.Count > 1) clips.Sort((x, y) => x.A.CompareTo(y.A));
            return clips;
        }

        private static void TryAddBuildingEntranceClips(
            RoadGeom g, bool isLeft, Vector2[] bars, BuildingGuardEntry b, BuildingGuardGrid bldgGrid,
            WorldTerrainSampler terrain, float runStartCum, float runEndCum, List<(float A, float B)> clips)
        {
            var bPos = new Vector2(b.X, b.Z);
            if (!ProjectPointOntoRoadSide(g, isLeft, bars, bPos, out var sBldg, out var barAtB, out var outDir, out var roadDist))
                return;
            if (roadDist > MaxEntranceBldgDistM + MathF.Max(b.HalfW, b.HalfD)) return;
            if (Vector2.Dot(bPos - barAtB, outDir) <= 0.5f) return;

            OrientBuildingToRoad(b, barAtB, out var fCos, out var fSin, out var lotW, out var lotD);
            var setback = Vector2.Dot(bPos - barAtB, outDir) - lotD * 0.5f;
            if (setback < -1.5f || setback > MaxEntranceBldgDistM) return;

            if (b.IsCommercial)
            {
                if (SampleSideDropAtCum(g, isLeft, bars, sBldg, terrain) > MaxEntranceClipDropM) return;
                AddClipIfOverlaps(clips, sBldg - (lotW * 0.5f + CommEntranceExtraAlongM), sBldg + (lotW * 0.5f + CommEntranceExtraAlongM), runStartCum, runEndCum);
                return;
            }

            // Residential building: mirror unity-realistic-lots-access.js emitResidentialDriveway exact side/front choice
            var pref = JsDrivewayHash01(b.X - 5f, b.Z + 11f) > 0.5f ? 1f : -1f;
            var halfOpen = ResDrivewayHalfWidthM + DrivewayFlareClearMarginM;
            var mouthZ = lotD * 0.5f + 0.73f;

            var sideFound = TryClipResidentialMouth(g, isLeft, bars, b, bldgGrid, terrain, fCos, fSin, pref * (lotW * 0.5f + ResDrivewayOffsetPastWallM), mouthZ, halfOpen, runStartCum, runEndCum, clips)
                || TryClipResidentialMouth(g, isLeft, bars, b, bldgGrid, terrain, fCos, fSin, -pref * (lotW * 0.5f + ResDrivewayOffsetPastWallM), mouthZ, halfOpen, runStartCum, runEndCum, clips);
            if (!sideFound)
            {
                var frontSx = pref * MathF.Max(2.0f, lotW * 0.34f);
                TryClipResidentialMouth(g, isLeft, bars, b, bldgGrid, terrain, fCos, fSin, frontSx, mouthZ, halfOpen, runStartCum, runEndCum, clips);
            }
            // Also keep front pedestrian entry steps clear if a guardrail ends right on the front stair walk
            TryClipResidentialMouth(g, isLeft, bars, b, bldgGrid, terrain, fCos, fSin, 0f, mouthZ, 2.25f, runStartCum, runEndCum, clips);
        }

        private static bool TryClipResidentialMouth(
            RoadGeom g, bool isLeft, Vector2[] bars, BuildingGuardEntry self, BuildingGuardGrid bldgGrid,
            WorldTerrainSampler terrain, float fCos, float fSin, float localX, float localZ, float halfOpen,
            float runStartCum, float runEndCum, List<(float A, float B)> clips)
        {
            var mx = self.X + localX * fCos + localZ * fSin;
            var mz = self.Z - localX * fSin + localZ * fCos;
            var mPos = new Vector2(mx, mz);
            if (IsPointInsideOtherBuilding(mPos, self, bldgGrid)) return false;
            if (!ProjectPointOntoRoadSide(g, isLeft, bars, mPos, out var sMouth, out var barPt, out var outDir, out var dist))
                return false;
            if (dist > 22.0f || Vector2.Dot(mPos - barPt, outDir) <= -0.5f) return false;
            if (SampleSideDropAtCum(g, isLeft, bars, sMouth, terrain) > MaxEntranceClipDropM) return false;
            AddClipIfOverlaps(clips, sMouth - halfOpen, sMouth + halfOpen, runStartCum, runEndCum);
            return true;
        }

        private static void AddClipIfOverlaps(List<(float A, float B)> clips, float a, float b, float runA, float runB)
        {
            if (b <= runA + 0.05f || a >= runB - 0.05f) return;
            clips.Add((a, b));
        }

        private static void OrientBuildingToRoad(
            BuildingGuardEntry b, Vector2 roadPt, out float fCos, out float fSin, out float lotW, out float lotD)
        {
            var dx = roadPt.x - b.X; var dz = roadPt.y - b.Z;
            var px = dx * b.Cos - dz * b.Sin;
            var pz = dx * b.Sin + dz * b.Cos;
            int k;
            if (MathF.Abs(px) - b.HalfW > MathF.Abs(pz) - b.HalfD) k = px >= 0f ? 1 : 3;
            else k = pz >= 0f ? 0 : 2;
            var yaw = MathF.Atan2(b.Sin, b.Cos) + k * (MathF.PI * 0.5f);
            fCos = MathF.Cos(yaw); fSin = MathF.Sin(yaw);
            var swap = (k & 1) == 1;
            lotW = swap ? b.HalfD * 2f : b.HalfW * 2f;
            lotD = swap ? b.HalfW * 2f : b.HalfD * 2f;
        }

        private static float JsDrivewayHash01(float x, float z)
        {
            var s = Math.Sin(x * 12.9898 + z * 78.233) * 43758.5453;
            return (float)(s - Math.Floor(s));
        }

        private static bool IsPointInsideOtherBuilding(Vector2 p, BuildingGuardEntry self, BuildingGuardGrid grid)
        {
            var gx = (int)MathF.Floor(p.x / BldgGuardCellM);
            var gz = (int)MathF.Floor(p.y / BldgGuardCellM);
            if (!grid.Cells.TryGetValue(BuildingGuardGrid.Key(gx, gz), out var list)) return false;
            for (var i = 0; i < list.Count; i++)
            {
                var o = list[i];
                if (o.Equals(self)) continue;
                var dx = p.x - o.X; var dz = p.y - o.Z;
                if (MathF.Abs(dx * o.Cos - dz * o.Sin) <= o.HalfW + 0.65f
                    && MathF.Abs(dx * o.Sin + dz * o.Cos) <= o.HalfD + 0.65f)
                    return true;
            }
            return false;
        }

        private static bool ProjectPointOntoRoadSide(
            RoadGeom g, bool isLeft, Vector2[] bars, Vector2 p,
            out float sOut, out Vector2 barPt, out Vector2 outDir, out float bestDist)
        {
            sOut = 0f; barPt = default; outDir = Vector2.right; bestDist = float.MaxValue;
            var bestD2 = float.MaxValue;
            var found = false;
            for (var i = 1; i < bars.Length; i++)
            {
                var a = bars[i - 1]; var b = bars[i];
                var ab = b - a; var l2 = ab.sqrMagnitude;
                var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
                var q = a + ab * t;
                var d2 = (p - q).sqrMagnitude;
                if (d2 >= bestD2) continue;
                bestD2 = d2;
                barPt = q;
                sOut = g.Cum[i - 1] + (g.Cum[i] - g.Cum[i - 1]) * t;
                var nrm = Vector2.Lerp(g.Normals[i - 1], g.Normals[i], t);
                outDir = (isLeft ? -nrm : nrm).normalized;
                found = true;
            }
            if (found) bestDist = MathF.Sqrt(bestD2);
            return found;
        }

        private static float SampleSideDropAtCum(
            RoadGeom g, bool isLeft, Vector2[] bars, float sCum, WorldTerrainSampler terrain)
        {
            if (terrain == null) return 0f;
            var i = FindSegAtCum(g.Cum, sCum);
            var span = MathF.Max(1e-4f, g.Cum[i] - g.Cum[i - 1]);
            var t = Math.Clamp((sCum - g.Cum[i - 1]) / span, 0f, 1f);
            var pt = Vector2.Lerp(bars[i - 1], bars[i], t);
            var y0 = isLeft ? g.Sections[i - 1].YSideL : g.Sections[i - 1].YSideR;
            var y1 = isLeft ? g.Sections[i].YSideL : g.Sections[i].YSideR;
            return MathF.Max(0f, (y0 + (y1 - y0) * t) - terrain.Sample(pt.x, pt.y));
        }

        private static int FindSegAtCum(float[] cum, float s)
        {
            for (var i = 1; i < cum.Length; i++)
                if (s <= cum[i] + 1e-4f) return i;
            return cum.Length - 1;
        }

        private static void EmitEntranceClippedGuardrailRun(
            List<float> verts, RoadGeom g, bool isLeft, Vector2[] bars, SegEvalFlags[] segs,
            int runFirstSeg, int runLastSeg, List<(float A, float B)> clips, float inset, float lift,
            WorldTerrainSampler terrain)
        {
            var survivors = SubtractClipIntervals(g.Cum[runFirstSeg - 1], g.Cum[runLastSeg], clips);
            for (var r = 0; r < survivors.Count; r++)
            {
                var (subA, subB) = survivors[r];
                var len = subB - subA;
                if (len < MinGuardrailRunLenM && SampleMaxDropInRange(g, isLeft, bars, subA, subB, terrain) <= 1.25f)
                    continue;
                EmitClippedGuardrailSubRun(verts, g, isLeft, bars, segs, runFirstSeg, runLastSeg, subA, subB, inset, lift);
            }
        }

        private static List<(float A, float B)> SubtractClipIntervals(float startA, float endB, List<(float A, float B)> clips)
        {
            var cur = new List<(float A, float B)> { (startA, endB) };
            for (var c = 0; c < clips.Count && cur.Count > 0; c++)
            {
                var (ca, cb) = clips[c];
                var next = new List<(float A, float B)>(cur.Count + 1);
                for (var i = 0; i < cur.Count; i++)
                {
                    var (sa, sb) = cur[i];
                    if (cb <= sa || ca >= sb) { next.Add((sa, sb)); continue; }
                    if (ca > sa + 0.35f) next.Add((sa, ca));
                    if (cb < sb - 0.35f) next.Add((cb, sb));
                }
                cur = next;
            }
            return cur;
        }

        private static float SampleMaxDropInRange(
            RoadGeom g, bool isLeft, Vector2[] bars, float subA, float subB, WorldTerrainSampler terrain)
        {
            if (terrain == null) return 0f;
            var maxDrop = 0f;
            for (var s = subA; s <= subB + 0.01f; s += 2.5f)
            {
                var d = SampleSideDropAtCum(g, isLeft, bars, MathF.Min(s, subB), terrain);
                if (d > maxDrop) maxDrop = d;
            }
            return maxDrop;
        }

        private static void EmitClippedGuardrailSubRun(
            List<float> verts, RoadGeom g, bool isLeft, Vector2[] bars, SegEvalFlags[] segs,
            int runFirstSeg, int runLastSeg, float subA, float subB, float inset, float lift)
        {
            // Snap tiny <0.65m edge slivers inward (away from driveway, never toward it) so terminal wings stay full-length
            var firstSeg = Math.Max(runFirstSeg, FindSegAtCum(g.Cum, subA + 1e-3f));
            if (firstSeg < runLastSeg && g.Cum[firstSeg] - subA < MinClippedTerminalSnapM)
            {
                subA = g.Cum[firstSeg];
                firstSeg++;
            }
            var lastSeg = Math.Min(runLastSeg, FindSegAtCum(g.Cum, subB - 1e-3f));
            if (lastSeg > firstSeg && subB - g.Cum[lastSeg - 1] < MinClippedTerminalSnapM)
            {
                subB = g.Cum[lastSeg - 1];
                lastSeg--;
            }
            if (subB - subA < 0.5f || firstSeg > lastSeg) return;

            var nextPostDist = 0f;
            var postIdx = 0;
            var runDist = 0f;
            var cur = firstSeg;

            while (cur <= lastSeg)
            {
                var cCur = isLeft ? segs[cur].EffClipL : segs[cur].EffClipR;
                var segStart = g.Cum[cur - 1];
                var segSpan = MathF.Max(1e-4f, g.Cum[cur] - segStart);
                var clipTa = cur == firstSeg ? Math.Clamp((subA - segStart) / segSpan, 0f, 1f) : 0f;
                var clipTb = cur == lastSeg ? Math.Clamp((subB - segStart) / segSpan, 0f, 1f) : 1f;
                var ta = MathF.Max(clipTa, cCur.TA);
                var tb = MathF.Min(clipTb, cCur.TB);
                if (tb <= ta + 0.01f) { cur++; continue; }

                var isPartial = ta > 0.001f || tb < 0.999f;
                var s = cur - 1; var e = cur;
                if (!isPartial)
                    while (e < lastSeg && g.Cum[e + 1] <= subB + 1e-3f && CanMergeRailSeg(g, isLeft, bars, segs, s, e + 1)) e++;

                EvalGuardrailEndpoint(g, isLeft, bars, s, e, isPartial ? ta : 0f, inset, lift, out var p0, out var y0);
                EvalGuardrailEndpoint(g, isLeft, bars, s, e, isPartial ? tb : 1f, inset, lift, out var p1, out var y1);
                EmitGuardrailRunSpan(verts, p0, p1, y0, y1, cur == firstSeg, e == lastSeg, ref runDist, ref nextPostDist, ref postIdx);
                cur = e + 1;
            }
        }
    }
}
