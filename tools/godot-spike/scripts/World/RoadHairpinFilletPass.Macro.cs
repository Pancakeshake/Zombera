// RoadHairpinFilletPass.Macro.cs — macro-chord endpoint directions + short-bridge
// hairpin collapse. WorldSim pre-bends the last ~3 m of each leg, so the micro
// segment direction hid true ~20-degree V-wedges (endpoint dot read ~-0.27 while
// the real macro fold was -0.92). Sampling ~22 m down the leg exposes them to the
// existing deg-2 fillet, and a short antiparallel connecting stub (id=29554) is
// rewritten as one wide U-turn arc so the switchback can never show a sharp tip.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static partial class RoadHairpinFilletPass
    {
        private const float BridgeStubMaxLenM = 16.0f;
        private const float BridgeLegMinLenM = 25.0f;

        // Unit direction from an endpoint toward the point ~22 m of arc-length down the
        // polyline, so a leg pre-bent in its first few metres still reads as straight.
        private static Vector2 MacroOutDir(Zombera.World.Roads.RoadPolyline road, bool atEnd)
        {
            var p = road.pointsXZ;
            var n = p.Count;
            var ep = atEnd ? new Vector2(p[n - 1].x, p[n - 1].y) : new Vector2(p[0].x, p[0].y);
            var target = MathF.Min(22.0f, RawLength(road) * 0.45f);
            var step = atEnd ? -1 : 1;
            var acc = 0f;
            var prev = ep;
            for (var i = atEnd ? n - 2 : 1; i >= 0 && i < n; i += step)
            {
                var c = new Vector2(p[i].x, p[i].y);
                acc += prev.DistanceTo(c);
                prev = c;
                if (acc >= target)
                {
                    var d = c - ep;
                    return d.LengthSquared() > 1e-6f ? d.Normalized() : d;
                }
            }
            var fd = prev - ep;
            return fd.LengthSquared() > 1e-6f ? fd.Normalized() : Vector2.Zero;
        }

        private static float RawLength(Zombera.World.Roads.RoadPolyline road)
        {
            var p = road.pointsXZ;
            var t = 0f;
            for (var i = 1; i < p.Count; i++)
                t += new Vector2(p[i].x, p[i].y).DistanceTo(new Vector2(p[i - 1].x, p[i - 1].y));
            return t;
        }

        // A short polyline whose two ends join antiparallel legs is the hidden half of a
        // switchback: trim both legs back and replace the stub with one wide U-turn arc.
        private static int FilletShortBridgeHairpins(LoadedWorldSimScene scene)
        {
            var roads = scene.Polylines;
            var branches = FindBranchRoads(roads);
            var fixes = 0;
            for (var si = 0; si < roads.Count; si++)
            {
                var s = roads[si];
                var sp = s.pointsXZ;
                if (sp == null || sp.Count < 2 || branches.Contains(si) || RawLength(s) > BridgeStubMaxLenM) continue;
                var s0 = new Vector2(sp[0].x, sp[0].y);
                var s1 = new Vector2(sp[^1].x, sp[^1].y);
                if (!FindBridgeLeg(roads, si, s0, out var ai, out var aAtEnd)) continue;
                if (!FindBridgeLeg(roads, si, s1, out var bi, out var bAtEnd) || ai == bi) continue;
                if ((-MacroOutDir(roads[ai], aAtEnd)).Dot(MacroOutDir(roads[bi], bAtEnd)) >= -0.50f) continue;
                if (TryBridgeFillet(roads[ai], aAtEnd, roads[bi], bAtEnd, s, s0, s1, scene.Terrain)) fixes++;
            }
            return fixes;
        }

        private static bool FindBridgeLeg(IReadOnlyList<Zombera.World.Roads.RoadPolyline> roads, int skip, Vector2 at, out int idx, out bool atEnd)
        {
            idx = -1;
            atEnd = false;
            var best = EndpointMergeTolM * EndpointMergeTolM;
            for (var i = 0; i < roads.Count; i++)
            {
                var p = roads[i].pointsXZ;
                if (i == skip || p == null || p.Count < 2 || RawLength(roads[i]) < BridgeLegMinLenM) continue;
                var ds = new Vector2(p[0].x, p[0].y).DistanceSquaredTo(at);
                var de = new Vector2(p[^1].x, p[^1].y).DistanceSquaredTo(at);
                if (ds < best) { best = ds; idx = i; atEnd = false; }
                if (de < best) { best = de; idx = i; atEnd = true; }
            }
            return idx >= 0;
        }

        private static bool TryBridgeFillet(Zombera.World.Roads.RoadPolyline roadA, bool aAtEnd, Zombera.World.Roads.RoadPolyline roadB, bool bAtEnd, Zombera.World.Roads.RoadPolyline bridge, Vector2 s0, Vector2 s1, WorldTerrainSampler terrain)
        {
            var ptsA = ExtractPoints(roadA, reverse: !aAtEnd, out var yA);
            var ptsB = ExtractPoints(roadB, reverse: bAtEnd, out var yB);
            if (ptsA.Count < 2 || ptsB.Count < 2) return false;
            var lenA = PolyLength(ptsA, out var cumA);
            var lenB = PolyLength(ptsB, out var cumB);
            var hw = MathF.Max(2.6f, MathF.Max(roadA.widthMeters, roadB.widthMeters) * 0.5f);
            var availLeg = MathF.Min(lenA, lenB);
            var prelim = MathF.Min(Math.Clamp(hw * 2.5f, 8.0f, 20.0f), availLeg * 0.42f);
            if (prelim < 4.0f) return false;
            SampleAlong(ptsA, cumA, lenA - prelim, out var d0A);
            SampleAlong(ptsB, cumB, prelim, out var d0B);
            var fold = d0A.Dot(d0B);
            if (fold >= AcuteDotThreshold) return false;
            var cut = AcuteSetback(fold, hw, availLeg);
            if (cut < 4.0f) return false;
            var sIn = lenA - cut;
            var pIn = SampleAlong(ptsA, cumA, sIn, out var dirIn);
            var pOut = SampleAlong(ptsB, cumB, cut, out var dirOut);
            var arc = BuildFilletArc(pIn, (s0 + s1) * 0.5f, pOut, dirIn, dirOut, hw, cut);
            var yIn = SampleY(ptsA, cumA, yA, sIn, terrain);
            var yOut = SampleY(ptsB, cumB, yB, cut, terrain);
            var newA = TrimPrefix(ptsA, cumA, sIn, yA, out var newYA);
            if (newA.Count < 2) return false;
            var newB = new List<Vector2>(ptsB.Count);
            var newYB = yB != null ? new List<float>(ptsB.Count) : null;
            AppendSuffix(ptsB, cumB, cut, yB, newB, newYB);
            if (newB.Count < 2) return false;
            WriteBack(roadA, newA, newYA, reverse: !aAtEnd);
            WriteBack(roadB, newB, newYB, reverse: bAtEnd);
            var arcPts = new List<Vector2>(arc.Length);
            var arcY = yA != null || yB != null ? new List<float>(arc.Length) : null;
            for (var k = 0; k < arc.Length; k++)
                AddArcSample(arcPts, arcY, arc[k], Mathf.Lerp(yIn, yOut, k / (float)(arc.Length - 1)), terrain, arcY != null);
            WriteBack(bridge, arcPts, arcY, reverse: false);
            if (cut > _maxCutM) _maxCutM = cut;
            return true;
        }
    }
}
