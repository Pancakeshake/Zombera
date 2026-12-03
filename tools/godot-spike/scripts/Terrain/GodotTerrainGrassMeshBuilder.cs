// GodotTerrainGrassMeshBuilder.cs — Builds sculpted, opaque multi-blade 3D grass clump ArrayMeshes
// (hero 7-blade tuft + lightweight 4-blade outer meadow clump) with curved tapered geometry,
// root-to-tip UV.y=[0..1], and soft upward-biased normals that blend seamlessly into terrain lighting.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public static class GodotTerrainGrassMeshBuilder
    {
        private readonly struct BladeSpec
        {
            public readonly float OffsetX, OffsetZ, YawRad, HeightM, BaseWidthM, ArchM;
            public BladeSpec(float ox, float oz, float yawDeg, float h, float w, float arch)
            {
                OffsetX = ox; OffsetZ = oz; YawRad = Mathf.DegToRad(yawDeg);
                HeightM = h; BaseWidthM = w; ArchM = arch;
            }
        }

        // 9 varied fanned blades (~36 triangles, ~0.52m spread) for lush close-up sunlit lawns & meadows (0..32m).
        private static readonly BladeSpec[] HeroBlades =
        {
            new( 0.00f,  0.00f,   8f, 0.31f, 0.064f, 0.095f),
            new( 0.14f,  0.09f,  58f, 0.26f, 0.060f, 0.115f),
            new(-0.13f,  0.11f, 118f, 0.29f, 0.062f, 0.105f),
            new(-0.17f, -0.08f, 184f, 0.23f, 0.058f, 0.120f),
            new( 0.11f, -0.15f, 248f, 0.28f, 0.060f, 0.100f),
            new( 0.23f, -0.02f, 308f, 0.21f, 0.056f, 0.118f),
            new(-0.04f, -0.21f,  34f, 0.24f, 0.058f, 0.095f),
            new( 0.05f,  0.22f, 152f, 0.22f, 0.056f, 0.110f),
            new(-0.22f,  0.03f, 282f, 0.25f, 0.058f, 0.108f),
        };

        // 5 broader blades (~15 triangles, ~0.76m spread) for rolling mid-distance meadows (27..64m).
        private static readonly BladeSpec[] MeadowBlades =
        {
            new( 0.00f,  0.00f,  15f, 0.40f, 0.105f, 0.140f),
            new( 0.24f,  0.16f,  92f, 0.34f, 0.098f, 0.150f),
            new(-0.23f,  0.14f, 174f, 0.38f, 0.102f, 0.135f),
            new(-0.12f, -0.24f, 252f, 0.32f, 0.096f, 0.145f),
            new( 0.21f, -0.18f, 324f, 0.35f, 0.098f, 0.142f),
        };

        public static ArrayMesh BuildHeroGrassTuftMesh() => BuildClumpMesh(HeroBlades, segments: 2);

        public static ArrayMesh BuildOuterMeadowClumpMesh() => BuildClumpMesh(MeadowBlades, segments: 1);

        private static ArrayMesh BuildClumpMesh(BladeSpec[] specs, int segments)
        {
            var verts = new List<Vector3>(specs.Length * (segments * 2 + 3));
            var norms = new List<Vector3>(specs.Length * (segments * 2 + 3));
            var uvs = new List<Vector2>(specs.Length * (segments * 2 + 3));
            var indices = new List<int>(specs.Length * (segments * 6 + 3));

            for (var i = 0; i < specs.Length; i++)
                AppendTaperedBlade(specs[i], segments, verts, norms, uvs, indices);

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = norms.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();

            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }

        private static void AppendTaperedBlade(
            BladeSpec b, int segments,
            List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> indices)
        {
            var cos = MathF.Cos(b.YawRad);
            var sin = MathF.Sin(b.YawRad);
            var right = new Vector3(cos, 0f, -sin);
            var fwd = new Vector3(sin, 0f, cos);
            var basePos = new Vector3(b.OffsetX, -0.025f, b.OffsetZ); // sink root 2.5cm so blades stay planted on micro-slopes

            var startVert = verts.Count;
            for (var s = 0; s <= segments; s++)
            {
                var t = s / (float)(segments + 1);
                var halfW = b.BaseWidthM * 0.5f * (1f - t * 0.72f);
                var y = b.HeightM * t;
                var lean = b.ArchM * (t * t);
                var center = basePos + new Vector3(0f, y, 0f) + fwd * lean;
                var normal = (Vector3.Up * 0.78f + fwd * (0.32f + t * 0.30f)).Normalized();

                verts.Add(center - right * halfW);
                verts.Add(center + right * halfW);
                norms.Add((normal - right * 0.14f).Normalized());
                norms.Add((normal + right * 0.14f).Normalized());
                uvs.Add(new Vector2(0f, t));
                uvs.Add(new Vector2(1f, t));
            }

            // Sharp arched tip vertex at UV.y = 1.0
            var tipPos = basePos + new Vector3(0f, b.HeightM, 0f) + fwd * b.ArchM;
            var tipNorm = (Vector3.Up * 0.72f + fwd * 0.68f).Normalized();
            var tipIdx = verts.Count;
            verts.Add(tipPos);
            norms.Add(tipNorm);
            uvs.Add(new Vector2(0.5f, 1.0f));

            // Quad strips for lower/mid segments
            for (var s = 0; s < segments; s++)
            {
                var r0 = startVert + s * 2;
                var r1 = r0 + 2;
                indices.Add(r0); indices.Add(r0 + 1); indices.Add(r1);
                indices.Add(r0 + 1); indices.Add(r1 + 1); indices.Add(r1);
            }

            // Tip triangle
            var topRow = startVert + segments * 2;
            indices.Add(topRow);
            indices.Add(topRow + 1);
            indices.Add(tipIdx);
        }
    }
}
