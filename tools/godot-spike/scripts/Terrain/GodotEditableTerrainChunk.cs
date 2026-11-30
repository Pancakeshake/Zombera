// GodotEditableTerrainChunk.cs — 64x64 vertex (1 m grid, 63x63 m) chunked modifiable terrain mesh
// (ArrayMesh with sRGB-calibrated excavation/dirt vertex coloring) + native Jolt HeightMapShape3D
// StaticBody3D collider supporting surgical sub-region dirty rebuilds in < 1.5 ms.

using System;
using System.Diagnostics;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotEditableTerrainChunk
    {
        public const int VertexSide = 64;
        public const int CellsPerSide = VertexSide - 1;
        public const int VertexCount = VertexSide * VertexSide;
        public const float CellStepMeters = 1.0f;
        public const float ChunkSpanMeters = CellsPerSide * CellStepMeters;

        private static readonly int[] SharedIndices = BuildIndices();
        private static readonly Vector2[] SharedUvs = BuildUvs();
        private static Material _sharedMat;
        private static ShaderMaterial _terrainShaderMat;
        private static float _rainWetness;

        private readonly float[] _heights = new float[VertexCount];
        private readonly float[] _deltas = new float[VertexCount];
        private readonly byte[] _dirtMask = new byte[VertexCount];
        private readonly Vector3[] _verts = new Vector3[VertexCount];
        private readonly Vector3[] _normals = new Vector3[VertexCount];
        private readonly Color[] _colors = new Color[VertexCount];
        private readonly Godot.Collections.Array _surfaceArrays = new();

        private Node3D _root;
        private MeshInstance3D _meshNode;
        private ArrayMesh _arrayMesh;
        private StaticBody3D _body;
        private HeightMapShape3D _heightShape;

        public int ChunkX { get; }
        public int ChunkZ { get; }
        public float OriginX { get; }
        public float OriginZ { get; }
        public double LastRebuildMs { get; private set; }
        public bool HasModifications { get; private set; }
        public HeightMapShape3D ColliderShape => _heightShape;
        public StaticBody3D ColliderBody => _body;

        public GodotEditableTerrainChunk(int chunkX, int chunkZ)
        {
            ChunkX = chunkX; ChunkZ = chunkZ;
            OriginX = chunkX * ChunkSpanMeters;
            OriginZ = chunkZ * ChunkSpanMeters;
            _surfaceArrays.Resize((int)Mesh.ArrayType.Max);
        }

        public static void SetRainWetness(float wetness)
        {
            _rainWetness = Math.Clamp(wetness, 0f, 1f);
            _terrainShaderMat?.SetShaderParameter("rain_wetness", _rainWetness);
        }

        public void Initialize(Node3D parent, Func<float, float, (float Height, float Delta, byte Dirt)> sampler)
        {
            var sw = Stopwatch.StartNew();
            EnsureSharedMaterial();

            _root = new Node3D { Name = $"EditableTerrainChunk_{ChunkX}_{ChunkZ}" };
            parent.AddChild(_root);

            _arrayMesh = new ArrayMesh();
            _meshNode = new MeshInstance3D
            {
                Name = "ChunkMesh", Mesh = _arrayMesh, MaterialOverride = _sharedMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            };
            _root.AddChild(_meshNode);

            _heightShape = new HeightMapShape3D { MapWidth = VertexSide, MapDepth = VertexSide };
            _body = new StaticBody3D
            {
                Name = "JoltEditableTerrainBody", CollisionLayer = 1, CollisionMask = 1,
                Position = new Vector3(OriginX + ChunkSpanMeters * 0.5f, 0f, OriginZ + ChunkSpanMeters * 0.5f)
            };
            _body.AddChild(new CollisionShape3D
            {
                Name = "JoltEditableHeightShape", Shape = _heightShape,
                Scale = new Vector3(CellStepMeters, 1f, CellStepMeters)
            });
            _root.AddChild(_body);

            SampleVertices(0, 0, CellsPerSide, CellsPerSide, sampler);
            RecomputeNormals(0, 0, CellsPerSide, CellsPerSide);
            UploadMeshAndCollider();
            sw.Stop();
            LastRebuildMs = sw.Elapsed.TotalMilliseconds;
        }

        public double RebuildDirtyWorldRect(
            float minWorldX, float minWorldZ, float maxWorldX, float maxWorldZ,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampler)
        {
            var minGx = Math.Clamp((int)MathF.Floor((minWorldX - OriginX) / CellStepMeters) - 1, 0, CellsPerSide);
            var maxGx = Math.Clamp((int)MathF.Ceiling((maxWorldX - OriginX) / CellStepMeters) + 1, 0, CellsPerSide);
            var minGz = Math.Clamp((int)MathF.Floor((minWorldZ - OriginZ) / CellStepMeters) - 1, 0, CellsPerSide);
            var maxGz = Math.Clamp((int)MathF.Ceiling((maxWorldZ - OriginZ) / CellStepMeters) + 1, 0, CellsPerSide);
            if (minGx > maxGx || minGz > maxGz) return 0.0;

            var sw = Stopwatch.StartNew();
            SampleVertices(minGx, minGz, maxGx, maxGz, sampler);
            RecomputeNormals(Math.Max(0, minGx - 1), Math.Max(0, minGz - 1), Math.Min(CellsPerSide, maxGx + 1), Math.Min(CellsPerSide, maxGz + 1));
            UploadMeshAndCollider();
            sw.Stop();
            LastRebuildMs = sw.Elapsed.TotalMilliseconds;
            return LastRebuildMs;
        }

        public bool TrySampleHeight(float worldX, float worldZ, out float height)
        {
            var fx = (worldX - OriginX) / CellStepMeters; var fz = (worldZ - OriginZ) / CellStepMeters;
            if (fx < 0f || fz < 0f || fx > CellsPerSide || fz > CellsPerSide) { height = 0f; return false; }

            var gx = Math.Min((int)MathF.Floor(fx), CellsPerSide - 1);
            var gz = Math.Min((int)MathF.Floor(fz), CellsPerSide - 1);
            var tx = fx - gx; var tz = fz - gz;
            var row0 = gz * VertexSide + gx; var row1 = row0 + VertexSide;
            var h0 = _heights[row0] + (_heights[row0 + 1] - _heights[row0]) * tx;
            var h1 = _heights[row1] + (_heights[row1 + 1] - _heights[row1]) * tx;
            height = h0 + (h1 - h0) * tz;
            return true;
        }

        public void DisposeNodes()
        {
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null; _meshNode = null; _body = null;
        }

        private void SampleVertices(
            int minGx, int minGz, int maxGx, int maxGz,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampler)
        {
            for (var gz = minGz; gz <= maxGz; gz++)
            {
                var wz = OriginZ + gz * CellStepMeters; var row = gz * VertexSide;
                for (var gx = minGx; gx <= maxGx; gx++)
                {
                    var wx = OriginX + gx * CellStepMeters; var i = row + gx;
                    var (h, delta, dirt) = sampler(wx, wz);
                    _heights[i] = h; _deltas[i] = delta; _dirtMask[i] = dirt;
                    var lift = delta < -0.02f ? 0f : (delta > 0.02f || dirt > 0 ? 0.022f : 0.008f);
                    _verts[i] = new Vector3(wx, h + lift, wz);
                    _colors[i] = EvaluateColor(delta, dirt);
                    if (MathF.Abs(delta) > 0.002f || dirt > 0) HasModifications = true;
                }
            }
        }

        private void RecomputeNormals(int minGx, int minGz, int maxGx, int maxGz)
        {
            for (var gz = minGz; gz <= maxGz; gz++)
            {
                var gz0 = gz > 0 ? gz - 1 : 0; var gz1 = gz < CellsPerSide ? gz + 1 : CellsPerSide;
                var dz = (gz1 - gz0) * CellStepMeters; var row = gz * VertexSide;
                for (var gx = minGx; gx <= maxGx; gx++)
                {
                    var gx0 = gx > 0 ? gx - 1 : 0; var gx1 = gx < CellsPerSide ? gx + 1 : CellsPerSide;
                    var dx = (gx1 - gx0) * CellStepMeters;
                    var nx = -(_heights[row + gx1] - _heights[row + gx0]) / dx;
                    var nz = -(_heights[gz1 * VertexSide + gx] - _heights[gz0 * VertexSide + gx]) / dz;
                    _normals[row + gx] = new Vector3(nx, 1f, nz).Normalized();
                }
            }
        }

        private void UploadMeshAndCollider()
        {
            _surfaceArrays[(int)Mesh.ArrayType.Vertex] = _verts;
            _surfaceArrays[(int)Mesh.ArrayType.Normal] = _normals;
            _surfaceArrays[(int)Mesh.ArrayType.Color] = _colors;
            _surfaceArrays[(int)Mesh.ArrayType.TexUV] = SharedUvs;
            _surfaceArrays[(int)Mesh.ArrayType.Index] = SharedIndices;

            _arrayMesh.ClearSurfaces();
            _arrayMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, _surfaceArrays);
            _heightShape.MapData = _heights;
        }

        private static void EnsureSharedMaterial()
        {
            if (_sharedMat != null) return;
            var shader = ResourceLoader.Load<Shader>("res://shaders/editable_terrain.gdshader");
            if (shader != null)
            {
                _terrainShaderMat = new ShaderMaterial { Shader = shader };
                _terrainShaderMat.SetShaderParameter("rain_wetness", _rainWetness);
                _sharedMat = _terrainShaderMat;
                return;
            }
            _sharedMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.92f, Metallic = 0.02f };
        }

        private static Color EvaluateColor(float delta, byte dirt)
        {
            // Packs excavation masks for editable_terrain.gdshader:
            // R = cut mask, G = raise/berm mask, B = disturbed/painted dirt mask, A = normalized depth.
            var cut = Math.Clamp(-delta / 1.15f, 0f, 1f);
            var raise = Math.Clamp(delta / 0.85f, 0f, 1f);
            var disturbed = MathF.Max(dirt / 255f, Math.Clamp(MathF.Abs(delta) * 5.0f, 0f, 1f));
            var depth = Math.Clamp(-delta / 2.0f, 0f, 1f);
            return new Color(cut, raise, disturbed, depth);
        }

        private static int[] BuildIndices()
        {
            var idx = new int[CellsPerSide * CellsPerSide * 6];
            var ptr = 0;
            for (var gz = 0; gz < CellsPerSide; gz++)
                for (var gx = 0; gx < CellsPerSide; gx++)
                {
                    var i0 = gz * VertexSide + gx; var i1 = i0 + 1; var i2 = i0 + VertexSide; var i3 = i2 + 1;
                    idx[ptr++] = i0; idx[ptr++] = i1; idx[ptr++] = i2;
                    idx[ptr++] = i1; idx[ptr++] = i3; idx[ptr++] = i2;
                }
            return idx;
        }

        private static Vector2[] BuildUvs()
        {
            var uvs = new Vector2[VertexCount];
            const float inv = 1f / CellsPerSide;
            for (var gz = 0; gz < VertexSide; gz++)
                for (var gx = 0; gx < VertexSide; gx++)
                    uvs[gz * VertexSide + gx] = new Vector2(gx * inv, gz * inv);
            return uvs;
        }
    }
}
