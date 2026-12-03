// RoadHairpinFilletPass.TerrainBlend.cs — Subdivides long coalesced road deck spans, lifts sloped
// road cross-sections strictly above the exact 4 m rendered-terrain triangle envelope (including
// GodotLotGrader & shelf-blur upper bounds) with cross-slope adaptive clearance, and emits matte
// gravel/earth embankment skirts (-1.45 m toe embed) along both sides of every road segment.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static partial class RoadHairpinFilletPass
    {
        private const float TerrainGridStepM = 4.0f;
        private const float MaxDeckTriEdgeM = 5.8f;
        private const int MaxDeckSubdivDepth = 3;
        private const float SkirtSlopeWidthM = 1.65f;
        private const float SkirtToeEmbedM = 1.45f;
        private const float RoadSegCellM = 16.0f;

        private static readonly Color VergeTopColor = new(0.36f, 0.32f, 0.25f);
        private static readonly Color VergeToeColor = new(0.25f, 0.24f, 0.17f);

        private readonly struct RoadSeg2D
        {
            public readonly int RoadIdx;
            public readonly float Ax, Az, Ex, Ez, Len2, ClearR;
            public RoadSeg2D(int roadIdx, float ax, float az, float bx, float bz, float clearR)
            {
                RoadIdx = roadIdx; Ax = ax; Az = az; Ex = bx - ax; Ez = bz - az;
                Len2 = MathF.Max(1e-4f, Ex * Ex + Ez * Ez); ClearR = clearR;
            }
        }

        private sealed class TerrainEnvelopeCache
        {
            private readonly WorldTerrainSampler _terrain;
            private readonly GodotLotGrader _grader;
            private readonly Dictionary<long, float> _graded = new(16384);
            private readonly Dictionary<long, float> _upper = new(16384);

            public TerrainEnvelopeCache(WorldTerrainSampler terrain, GodotLotGrader grader)
            {
                _terrain = terrain;
                _grader = grader;
            }

            public float SampleEnvelope(float x, float z, out float slope)
            {
                float fx = x / TerrainGridStepM, fz = z / TerrainGridStepM;
                int gx = (int)MathF.Floor(fx), gz = (int)MathF.Floor(fz);
                float u = fx - gx, v = fz - gz;

                float h00 = GetUpper(gx, gz);
                float h10 = GetUpper(gx + 1, gz);
                float h01 = GetUpper(gx, gz + 1);
                float h11 = GetUpper(gx + 1, gz + 1);

                float triY = (u + v <= 1f)
                    ? h00 + u * (h10 - h00) + v * (h01 - h00)
                    : h11 + (1f - u) * (h01 - h11) + (1f - v) * (h10 - h11);
                float dhdx = ((h10 - h00) + (h11 - h01)) * (0.5f / TerrainGridStepM);
                float dhdz = ((h01 - h00) + (h11 - h10)) * (0.5f / TerrainGridStepM);
                slope = MathF.Sqrt(dhdx * dhdx + dhdz * dhdz);

                float rawY = _terrain.Sample(x, z);
                return MathF.Max(rawY, triY);
            }

            public float SampleCrossSectionBoost(float x, float z, float centerEnvY, float slope)
            {
                if (slope < 0.04f) return 0f;
                const float probe = 1.45f;
                float n0 = SampleEnvelope(x + probe, z, out _);
                float n1 = SampleEnvelope(x - probe, z, out _);
                float n2 = SampleEnvelope(x, z + probe, out _);
                float n3 = SampleEnvelope(x, z - probe, out _);
                float maxEdge = MathF.Max(MathF.Max(n0, n1), MathF.Max(n2, n3));
                float crossCap = MathF.Min(0.45f, 0.16f + slope * 0.45f);
                return Math.Clamp(maxEdge - crossCap - centerEnvY, 0f, 0.24f);
            }

            private float GetGraded(int gx, int gz)
            {
                var k = PackGrid(gx, gz);
                if (_graded.TryGetValue(k, out var y)) return y;
                float wx = gx * TerrainGridStepM, wz = gz * TerrainGridStepM;
                var raw = _terrain.Sample(wx, wz);
                y = _grader == null ? raw : _grader.Grade(wx, wz, raw);
                _graded[k] = y;
                return y;
            }

            // Conservative upper envelope accounting for the 3-pass 5x5 shelf blur used on near terrain tiles.
            private float GetUpper(int gx, int gz)
            {
                var k = PackGrid(gx, gz);
                if (_upper.TryGetValue(k, out var up)) return up;
                float c = GetGraded(gx, gz);
                float lo = c, hi = c;
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var v = GetGraded(gx + dx, gz + dz);
                    if (v < lo) lo = v;
                    if (v > hi) hi = v;
                }
                up = c;
                if (hi - lo >= 1.15f)
                {
                    float sum = 0f;
                    for (var dz = -2; dz <= 2; dz++)
                    for (var dx = -2; dx <= 2; dx++) sum += GetGraded(gx + dx, gz + dz);
                    up = MathF.Max(c, sum / 25f);
                }
                _upper[k] = up;
                return up;
            }

            private static long PackGrid(int gx, int gz) => ((long)gx << 32) | (uint)gz;
        }

        public static void BlendRoadMeshWithTerrain(
            LoadedWorldSimScene scene, GodotLotGrader grader, Vector2 focus, float radius,
            ref Vector3[] verts, ref Vector3[] norms, ref Color[] cols, ref int tris)
        {
            if (scene?.Terrain == null || verts == null || verts.Length < 3) return;
            var env = new TerrainEnvelopeCache(scene.Terrain, grader);

            var outV = new List<Vector3>(verts.Length + verts.Length / 3);
            var outN = new List<Vector3>(norms.Length + norms.Length / 3);
            var outC = new List<Color>(cols.Length + cols.Length / 3);

            for (var t = 0; t + 2 < verts.Length; t += 3)
            {
                Vector3 a = verts[t], b = verts[t + 1], c = verts[t + 2];
                if (a == b || b == c || a == c) continue;
                Vector3 na = norms[t], nb = norms[t + 1], nc = norms[t + 2];
                Color ca = cols[t], cb = cols[t + 1], cc = cols[t + 2];

                if (MathF.Abs(na.Y) >= 0.65f)
                    SubdivideDeckTri(env, a, b, c, na, nb, nc, ca, cb, cc, 0, outV, outN, outC);
                else
                    EmitTri(outV, outN, outC, a, b, c, na, nb, nc, ca, cb, cc);
            }

            LiftRoadVerticesAboveEnvelope(scene.Terrain, env, outV, outN, outC);
            EmitTerrainHuggingShoulderSkirts(scene, env, focus, radius, outV, outN, outC);

            verts = outV.ToArray();
            norms = outN.ToArray();
            cols = outC.ToArray();
            tris = verts.Length / 3;
        }

        private static void SubdivideDeckTri(
            TerrainEnvelopeCache env,
            Vector3 a, Vector3 b, Vector3 c,
            Vector3 na, Vector3 nb, Vector3 nc,
            Color ca, Color cb, Color cc,
            int depth, List<Vector3> outV, List<Vector3> outN, List<Color> outC)
        {
            if (depth >= MaxDeckSubdivDepth)
            {
                EmitTri(outV, outN, outC, a, b, c, na, nb, nc, ca, cb, cc);
                return;
            }
            float dab = DistXZ2(a, b), dbc = DistXZ2(b, c), dca = DistXZ2(c, a);
            float max2 = MathF.Max(dab, MathF.Max(dbc, dca));
            bool split = max2 > MaxDeckTriEdgeM * MaxDeckTriEdgeM;
            if (!split && max2 > 3.2f * 3.2f)
            {
                float cx = (a.X + b.X + c.X) / 3f, cy = (a.Y + b.Y + c.Y) / 3f, cz = (a.Z + b.Z + c.Z) / 3f;
                split = env.SampleEnvelope(cx, cz, out _) + 0.08f > cy;
            }
            if (!split)
            {
                EmitTri(outV, outN, outC, a, b, c, na, nb, nc, ca, cb, cc);
                return;
            }

            if (dab >= dbc && dab >= dca)
            {
                Vector3 m = (a + b) * 0.5f; Vector3 nm = (na + nb).Normalized(); Color cm = ca.Lerp(cb, 0.5f);
                SubdivideDeckTri(env, a, m, c, na, nm, nc, ca, cm, cc, depth + 1, outV, outN, outC);
                SubdivideDeckTri(env, m, b, c, nm, nb, nc, cm, cb, cc, depth + 1, outV, outN, outC);
            }
            else if (dbc >= dca)
            {
                Vector3 m = (b + c) * 0.5f; Vector3 nm = (nb + nc).Normalized(); Color cm = cb.Lerp(cc, 0.5f);
                SubdivideDeckTri(env, a, b, m, na, nb, nm, ca, cb, cm, depth + 1, outV, outN, outC);
                SubdivideDeckTri(env, a, m, c, na, nm, nc, ca, cm, cc, depth + 1, outV, outN, outC);
            }
            else
            {
                Vector3 m = (c + a) * 0.5f; Vector3 nm = (nc + na).Normalized(); Color cm = cc.Lerp(ca, 0.5f);
                SubdivideDeckTri(env, a, b, m, na, nb, nm, ca, cb, cm, depth + 1, outV, outN, outC);
                SubdivideDeckTri(env, m, b, c, nm, nb, nc, cm, cb, cc, depth + 1, outV, outN, outC);
            }
        }

        private static void LiftRoadVerticesAboveEnvelope(
            WorldTerrainSampler terrain, TerrainEnvelopeCache env,
            List<Vector3> verts, List<Vector3> norms, List<Color> cols)
        {
            for (var i = 0; i < verts.Count; i++)
            {
                var v = verts[i];
                float rawY = terrain.Sample(v.X, v.Z);
                float envY = env.SampleEnvelope(v.X, v.Z, out float slope);

                // Keep buried embankment toes anchored deeply into the hillside with zero floating edges.
                if (v.Y < rawY - 0.08f)
                {
                    v.Y = MathF.Min(v.Y, envY - SkirtToeEmbedM);
                    verts[i] = v;
                    continue;
                }

                float crossBoost = env.SampleCrossSectionBoost(v.X, v.Z, envY, slope);
                float adaptiveClear = 0.08f + Math.Clamp(slope * 0.42f, 0f, 0.22f);
                float targetDeckY = envY + crossBoost + adaptiveClear;
                float spatialLift = MathF.Max(0f, targetDeckY - (rawY + 0.18f));
                float liftedY = v.Y + spatialLift;

                if (norms[i].Y >= 0.65f)
                {
                    var c = cols[i];
                    bool isBrightPaint = MathF.Max(c.R, MathF.Max(c.G, c.B)) >= 0.50f && v.Y <= rawY + 0.45f;
                    liftedY = MathF.Max(liftedY, isBrightPaint ? targetDeckY + 0.026f : targetDeckY);
                }

                v.Y = liftedY;
                verts[i] = v;
            }
        }

        private static void EmitTerrainHuggingShoulderSkirts(
            LoadedWorldSimScene scene, TerrainEnvelopeCache env, Vector2 focus, float radius,
            List<Vector3> outV, List<Vector3> outN, List<Color> outC)
        {
            var localRoads = scene.QueryPolylinesNear(focus.X, focus.Y, radius);
            if (localRoads == null || localRoads.Count == 0) return;

            var grid = BuildRoadSegGrid(localRoads);
            var r2 = (radius + 10f) * (radius + 10f);
            for (var ri = 0; ri < localRoads.Count; ri++)
            {
                var road = localRoads[ri];
                var pts = road?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                float halfW = road.widthMeters > 0f ? road.widthMeters * 0.5f : 3.5f;
                float edgeOff = halfW + (road.roadClass == RoadClass.Highway ? 1.12f : 1.48f);

                for (var s = 0; s + 1 < pts.Count; s++)
                {
                    Vector2 p0 = new(pts[s].x, pts[s].y), p1 = new(pts[s + 1].x, pts[s + 1].y);
                    if (p0.DistanceSquaredTo(focus) > r2 && p1.DistanceSquaredTo(focus) > r2) continue;
                    EmitRoadSegmentSkirts(ri, p0, p1, edgeOff, scene.Terrain, env, grid, outV, outN, outC);
                }
            }
        }

        private static void EmitRoadSegmentSkirts(
            int selfRoadIdx, Vector2 p0, Vector2 p1, float edgeOff,
            WorldTerrainSampler terrain, TerrainEnvelopeCache env, Dictionary<long, List<RoadSeg2D>> grid,
            List<Vector3> outV, List<Vector3> outN, List<Color> outC)
        {
            var d = p1 - p0;
            float len = d.Length();
            if (len < 0.6f) return;
            var right = new Vector2(-d.Y / len, d.X / len);
            int steps = Math.Max(1, (int)MathF.Ceiling(len / 5.0f));

            for (var side = -1; side <= 1; side += 2)
            {
                var outDir = right * side;
                var nOut = new Vector3(outDir.X * 0.52f, 0.854f, outDir.Y * 0.52f).Normalized();
                for (var k = 0; k < steps; k++)
                {
                    float t0 = k / (float)steps, t1 = (k + 1) / (float)steps;
                    Vector2 a = p0.Lerp(p1, t0), b = p0.Lerp(p1, t1);
                    Vector2 e0 = a + outDir * edgeOff, e1 = b + outDir * edgeOff;
                    Vector2 w0 = e0 + outDir * SkirtSlopeWidthM, w1 = e1 + outDir * SkirtSlopeWidthM;
                    Vector2 midE = (e0 + e1) * 0.5f, midW = (w0 + w1) * 0.5f;
                    if (!IsPointClearOfOtherRoads(selfRoadIdx, midE.X, midE.Y, 0.45f, grid)) continue;
                    if (!IsPointClearOfOtherRoads(selfRoadIdx, midW.X, midW.Y, 0.25f, grid)) continue;

                    float ye0 = ComputeLiftedEdgeTopY(terrain, env, e0.X, e0.Y) - 0.04f;
                    float ye1 = ComputeLiftedEdgeTopY(terrain, env, e1.X, e1.Y) - 0.04f;
                    float yw0 = MathF.Min(terrain.Sample(w0.X, w0.Y), env.SampleEnvelope(w0.X, w0.Y, out _)) - SkirtToeEmbedM;
                    float yw1 = MathF.Min(terrain.Sample(w1.X, w1.Y), env.SampleEnvelope(w1.X, w1.Y, out _)) - SkirtToeEmbedM;

                    Vector3 ve0 = new(e0.X, ye0, e0.Y), ve1 = new(e1.X, ye1, e1.Y);
                    Vector3 vw0 = new(w0.X, yw0, w0.Y), vw1 = new(w1.X, yw1, w1.Y);
                    EmitTri(outV, outN, outC, ve0, ve1, vw1, nOut, nOut, nOut, VergeTopColor, VergeTopColor, VergeToeColor);
                    EmitTri(outV, outN, outC, ve0, vw1, vw0, nOut, nOut, nOut, VergeTopColor, VergeToeColor, VergeToeColor);
                }
            }
        }

        private static float ComputeLiftedEdgeTopY(WorldTerrainSampler terrain, TerrainEnvelopeCache env, float x, float z)
        {
            float rawY = terrain.Sample(x, z);
            float envY = env.SampleEnvelope(x, z, out float slope);
            float crossBoost = env.SampleCrossSectionBoost(x, z, envY, slope);
            float adaptiveClear = 0.08f + Math.Clamp(slope * 0.42f, 0f, 0.22f);
            return MathF.Max(rawY + 0.22f, envY + crossBoost + adaptiveClear);
        }

        private static Dictionary<long, List<RoadSeg2D>> BuildRoadSegGrid(IReadOnlyList<RoadPolyline> roads)
        {
            var grid = new Dictionary<long, List<RoadSeg2D>>(4096);
            for (var ri = 0; ri < roads.Count; ri++)
            {
                var r = roads[ri];
                var pts = r?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                float clearR = (r.widthMeters > 0f ? r.widthMeters * 0.5f : 3.5f) + 1.55f;
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    float ax = pts[i].x, az = pts[i].y, bx = pts[i + 1].x, bz = pts[i + 1].y;
                    var seg = new RoadSeg2D(ri, ax, az, bx, bz, clearR);
                    int x0 = (int)MathF.Floor((MathF.Min(ax, bx) - clearR) / RoadSegCellM);
                    int x1 = (int)MathF.Floor((MathF.Max(ax, bx) + clearR) / RoadSegCellM);
                    int z0 = (int)MathF.Floor((MathF.Min(az, bz) - clearR) / RoadSegCellM);
                    int z1 = (int)MathF.Floor((MathF.Max(az, bz) + clearR) / RoadSegCellM);
                    for (var gz = z0; gz <= z1; gz++)
                    for (var gx = x0; gx <= x1; gx++)
                    {
                        var k = CellKey(gx, gz);
                        if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<RoadSeg2D>(4);
                        list.Add(seg);
                    }
                }
            }
            return grid;
        }

        private static bool IsPointClearOfOtherRoads(
            int selfRoadIdx, float x, float z, float extraPad, Dictionary<long, List<RoadSeg2D>> grid)
        {
            var k = CellKey((int)MathF.Floor(x / RoadSegCellM), (int)MathF.Floor(z / RoadSegCellM));
            if (!grid.TryGetValue(k, out var segs)) return true;
            for (var i = 0; i < segs.Count; i++)
            {
                var s = segs[i];
                if (s.RoadIdx == selfRoadIdx) continue;
                float px = x - s.Ax, pz = z - s.Az;
                float t = Math.Clamp((px * s.Ex + pz * s.Ez) / s.Len2, 0f, 1f);
                float dx = px - s.Ex * t, dz = pz - s.Ez * t;
                float r = s.ClearR + extraPad;
                if (dx * dx + dz * dz < r * r) return false;
            }
            return true;
        }

        private static float DistXZ2(Vector3 a, Vector3 b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz;
        }

        private static void EmitTri(
            List<Vector3> outV, List<Vector3> outN, List<Color> outC,
            Vector3 a, Vector3 b, Vector3 c,
            Vector3 na, Vector3 nb, Vector3 nc,
            Color ca, Color cb, Color cc)
        {
            outV.Add(a); outV.Add(b); outV.Add(c);
            outN.Add(na); outN.Add(nb); outN.Add(nc);
            outC.Add(ca); outC.Add(cb); outC.Add(cc);
        }
    }
}
