// RoadHairpinFilletPass.TerrainBlend.cs — Subdivides long coalesced road deck spans, lifts sloped
// road surfaces above the 4 m terrain envelope and preserves the clipped shoulders and retaining
// faces already emitted by RoadMeshStreamBuilder.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static partial class RoadHairpinFilletPass
    {
        private const float TerrainGridStepM = 4.0f;
        private const float MaxDeckTriEdgeM = 5.8f;
        private const int MaxDeckSubdivDepth = 3;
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
            ref Vector3[] verts, ref Vector3[] norms, ref Color[] cols, ref int tris, Func<float, float, float> surfaceHeight = null)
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

            LiftRoadVerticesAboveEnvelope(scene.Terrain, env, surfaceHeight, outV, outN, outC);
            UpdateDeckNormals(outV, outN);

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
            WorldTerrainSampler terrain, TerrainEnvelopeCache env, Func<float, float, float> surfaceHeight,
            List<Vector3> verts, List<Vector3> norms, List<Color> cols)
        {
            for (var i = 0; i < verts.Count; i++)
            {
                var v = verts[i];
                var c = cols[i];
                if (RoadMeshStreamBuilder.IsDirtSurface(c.R, c.G, c.B))
                {
                    float surface = surfaceHeight?.Invoke(v.X, v.Z) ?? terrain.Sample(v.X, v.Z);
                    float earthY = surface + RoadMeshStreamBuilder.DirtClearance(c.G);
                    float apron = RoadMeshStreamBuilder.DirtApronWeight(c.R);
                    v.Y = apron > 0f ? Mathf.Lerp(earthY, RaisedRoadHeight(terrain, env, surfaceHeight, v, norms[i], c), apron) : earthY;
                }
                else v.Y = RaisedRoadHeight(terrain, env, surfaceHeight, v, norms[i], c);
                verts[i] = v;
            }
        }

        private static float RaisedRoadHeight(WorldTerrainSampler terrain, TerrainEnvelopeCache env, Func<float, float, float> surfaceHeight, Vector3 v, Vector3 normal, Color color)
        {
            float rawY = terrain.Sample(v.X, v.Z);
            if (v.Y < rawY - 0.08f) return v.Y;
            // Lot grading can lift a tile above the raw heightfield. Its buried vertical faces must stay embedded.
            if (normal.Y < 0.65f && surfaceHeight != null && v.Y < surfaceHeight(v.X, v.Z) - 0.08f) return v.Y;
            float envY = env.SampleEnvelope(v.X, v.Z, out float slope);
            float crossBoost = env.SampleCrossSectionBoost(v.X, v.Z, envY, slope);
            float adaptiveClear = 0.08f + Math.Clamp(slope * 0.42f, 0f, 0.22f);
            float targetDeckY = envY + crossBoost + adaptiveClear;
            float liftedY = v.Y + MathF.Max(0f, targetDeckY - (rawY + 0.18f));
            if (normal.Y < 0.65f) return liftedY;
            bool bright = MathF.Max(color.R, MathF.Max(color.G, color.B)) >= 0.50f && v.Y <= rawY + 0.45f;
            return MathF.Max(liftedY, bright ? targetDeckY + 0.026f : targetDeckY);
        }

        private static void UpdateDeckNormals(List<Vector3> verts, List<Vector3> normals)
        {
            for (var i = 0; i < verts.Count; i += 3)
            {
                // The decoder marks pavement, paint and other top faces with Up. Structural faces carry authored normals.
                if (normals[i] != Vector3.Up || normals[i + 1] != Vector3.Up || normals[i + 2] != Vector3.Up) continue;
                var normal = (verts[i + 2] - verts[i]).Cross(verts[i + 1] - verts[i]);
                if (normal.LengthSquared() < 1e-8f) continue;
                normals[i] = normals[i + 1] = normals[i + 2] = (normal.Y < 0f ? -normal : normal).Normalized();
            }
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
