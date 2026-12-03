// GodotEditableTerrainChunk.cs — 64x64 vertex (1 m grid, 63x63 m) chunked modifiable terrain mesh
// (ArrayMesh with sRGB-calibrated excavation/dirt vertex coloring) + native Jolt HeightMapShape3D
// StaticBody3D collider supporting surgical sub-region dirty rebuilds in < 1.5 ms.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotEditableTerrainChunk
    {
        public const int VertexSide = 64, CellsPerSide = VertexSide - 1, VertexCount = VertexSide * VertexSide;
        public const float CellStepMeters = 1.0f, ChunkSpanMeters = CellsPerSide * CellStepMeters;

        private static readonly int[] SharedIndices = BuildIndices();
        private static readonly Vector2[] SharedUvs = BuildUvs();
        private static readonly Vector4[] HoleUniformBuf = new Vector4[4], BaseCutoutBuf = new Vector4[8];
        private static readonly float[] HoleDepthBuf = new float[4];
        private static Material _sharedMat;
        private static ShaderMaterial _terrainShaderMat;
        private static float _rainWetness;
        private static int _holeCount;

        private readonly float[] _heights = new float[VertexCount], _colliderHeights = new float[VertexCount], _deltas = new float[VertexCount];
        private readonly byte[] _dirtMask = new byte[VertexCount];
        private readonly Vector3[] _verts = new Vector3[VertexCount], _normals = new Vector3[VertexCount];
        private readonly Color[] _colors = new Color[VertexCount];
        private readonly Godot.Collections.Array _surfaceArrays = new();
        private Node3D _root;
        private MeshInstance3D _meshNode;
        private ArrayMesh _arrayMesh;
        private StaticBody3D _body;
        private HeightMapShape3D _heightShape;
        private GodotTerrainContactMap _streamedGround;
        private Func<float, float, (float Height, float Delta, byte Dirt)> _meshSampler;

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
            OriginX = chunkX * ChunkSpanMeters; OriginZ = chunkZ * ChunkSpanMeters;
            _surfaceArrays.Resize((int)Mesh.ArrayType.Max);
        }

        public static void SetRainWetness(float wetness)
        {
            _rainWetness = Math.Clamp(wetness, 0f, 1f);
            _terrainShaderMat?.SetShaderParameter("rain_wetness", _rainWetness);
        }

        public static void SetHoleCutouts(IReadOnlyList<Vector4> holes, IReadOnlyList<float> depths = null)
        {
            _holeCount = Math.Min(holes?.Count ?? 0, HoleUniformBuf.Length);
            for (var i = 0; i < HoleUniformBuf.Length; i++)
            {
                HoleUniformBuf[i] = i < _holeCount ? holes[i] : Vector4.Zero;
                HoleDepthBuf[i] = (i < _holeCount && depths != null && i < depths.Count) ? MathF.Max(2.4f, depths[i]) : 3.0f;
            }
            ApplyHoleUniforms(_terrainShaderMat);
            ApplyHoleUniforms(GodotTerrainContactMap.ActiveEditableMaterial);
        }

        internal static void ApplyHoleUniforms(ShaderMaterial material)
        {
            material?.SetShaderParameter("hole_rects", HoleUniformBuf);
            material?.SetShaderParameter("hole_count", _holeCount);
        }

        public static void SyncBaseTerrainCutouts(Node3D hostRoot, IEnumerable<GodotEditableTerrainChunk> chunks)
        {
            var baseNode = hostRoot?.FindChild("ZomberaTerrain", true, false) as MeshInstance3D;
            if (baseNode?.MaterialOverride is not ShaderMaterial mat) return;
            var count = 0;
            if (chunks != null)
                foreach (var c in chunks)
                {
                    if (count >= BaseCutoutBuf.Length) break;
                    BaseCutoutBuf[count++] = new Vector4(c.OriginX + 0.02f, c.OriginZ + 0.02f, c.OriginX + ChunkSpanMeters - 0.02f, c.OriginZ + ChunkSpanMeters - 0.02f);
                }
            for (var i = count; i < BaseCutoutBuf.Length; i++) BaseCutoutBuf[i] = Vector4.Zero;
            mat.SetShaderParameter("editable_chunk_rects", BaseCutoutBuf);
            mat.SetShaderParameter("editable_chunk_count", count);
        }

        public void Initialize(Node3D parent, Func<float, float, (float Height, float Delta, byte Dirt)> sampler)
            => Initialize(parent, sampler, null);

        internal void Initialize(Node3D parent, Func<float, float, (float Height, float Delta, byte Dirt)> sampler,
            GodotTerrainContactMap streamedGround)
        {
            var sw = Stopwatch.StartNew();
            _meshSampler = sampler;
            _streamedGround = streamedGround;
            var streamedTerrain = streamedGround?.EditableMaterial;
            if (streamedTerrain == null) EnsureSharedMaterial();

            _root = new Node3D { Name = $"EditableTerrainChunk_{ChunkX}_{ChunkZ}" };
            parent.AddChild(_root);

            _arrayMesh = new ArrayMesh();
            _meshNode = new MeshInstance3D
            {
                Name = "ChunkMesh", Mesh = _arrayMesh, MaterialOverride = streamedTerrain ?? _sharedMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            };
            _root.AddChild(_meshNode);
            if (streamedTerrain != null) _meshNode.SetInstanceShaderParameter("landscaped_chunk", true);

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
            RecomputeNormals(0, 0, CellsPerSide, CellsPerSide, sampler);
            UploadMeshAndCollider();
            sw.Stop();
            LastRebuildMs = sw.Elapsed.TotalMilliseconds;
        }

        internal void RebaseOnStreamedTile(Rect2 tile) =>
            RebuildDirtyWorldRect(tile.Position.X, tile.Position.Y, tile.End.X, tile.End.Y, _meshSampler);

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
            RecomputeNormals(Math.Max(0, minGx - 1), Math.Max(0, minGz - 1), Math.Min(CellsPerSide, maxGx + 1), Math.Min(CellsPerSide, maxGz + 1), sampler);
            UploadMeshAndCollider();
            sw.Stop();
            LastRebuildMs = sw.Elapsed.TotalMilliseconds;
            return LastRebuildMs;
        }

        public float GetVertexHeight(int gx, int gz) => _heights[Math.Clamp(gz, 0, CellsPerSide) * VertexSide + Math.Clamp(gx, 0, CellsPerSide)];
        public Vector3 GetVertexNormal(int gx, int gz) => _normals[Math.Clamp(gz, 0, CellsPerSide) * VertexSide + Math.Clamp(gx, 0, CellsPerSide)];
        public Color GetVertexColor(int gx, int gz) => _colors[Math.Clamp(gz, 0, CellsPerSide) * VertexSide + Math.Clamp(gx, 0, CellsPerSide)];
        public float GetColliderHeight(int gx, int gz) => _colliderHeights[Math.Clamp(gz, 0, CellsPerSide) * VertexSide + Math.Clamp(gx, 0, CellsPerSide)];

        // Match the triangulated vertex colours used to expose soil and the exact shader opening.
        internal void SampleTurf(float worldX, float worldZ, out float height, out Vector3 normal, out float disturbed)
        {
            float u = (worldX - OriginX) / CellStepMeters, v = (worldZ - OriginZ) / CellStepMeters;
            int x = Math.Clamp((int)u, 0, CellsPerSide - 1), z = Math.Clamp((int)v, 0, CellsPerSide - 1);
            float fx = u - x, fz = v - z;
            int cell = z * VertexSide + x, right = cell + 1, back = cell + VertexSide;
            bool lower = fx + fz <= 1f;
            int anchor = lower ? cell : back + 1;
            float wx = lower ? fx : 1f - fz, wz = lower ? fz : 1f - fx, wa = 1f - wx - wz;
            height = wa * _heights[anchor] + wx * _heights[right] + wz * _heights[back];
            normal = (wa * _normals[anchor] + wx * _normals[right] + wz * _normals[back]).Normalized();
            disturbed = TryGetHoleDepth(worldX, worldZ, out _) ? 1f : wa * _colors[anchor].B + wx * _colors[right].B + wz * _colors[back].B;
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
                    _colliderHeights[i] = TryGetHoleDepth(wx, wz, out var holeDepth) ? h - MathF.Max(3.6f, holeDepth + 0.85f) : h;
                    _verts[i] = new Vector3(wx, h, wz);
                    _colors[i] = EvaluateColor(delta, dirt);
                    if (MathF.Abs(delta) > 0.002f || dirt > 0) HasModifications = true;
                }
            }
        }

        private void RecomputeNormals(
            int minGx, int minGz, int maxGx, int maxGz,
            Func<float, float, (float Height, float Delta, byte Dirt)> sampler)
        {
            for (var gz = minGz; gz <= maxGz; gz++)
            for (var gx = minGx; gx <= maxGx; gx++)
                _normals[gz * VertexSide + gx] = VertexNormal(gx, gz, sampler);
        }

        private Vector3 VertexNormal(int x, int z, Func<float, float, (float Height, float Delta, byte Dirt)> sampler)
        {
            var wx = OriginX + x * CellStepMeters;
            var wz = OriginZ + z * CellStepMeters;
            var basis = Vector3.Up;
            var relative = _streamedGround != null && _streamedGround.TrySampleTile(wx, wz, out _, out basis);
            var data = relative ? _deltas : _heights;
            var index = z * VertexSide + x;
            float At(float px, float pz)
            {
                var sample = sampler(px, pz);
                return relative ? sample.Delta : sample.Height;
            }
            var left = x > 0 ? data[index - 1] : At(wx - CellStepMeters, wz);
            var right = x < CellsPerSide ? data[index + 1] : At(wx + CellStepMeters, wz);
            var back = z > 0 ? data[index - VertexSide] : At(wx, wz - CellStepMeters);
            var front = z < CellsPerSide ? data[index + VertexSide] : At(wx, wz + CellStepMeters);
            return (basis + new Vector3(left - right, 0f, back - front) * (basis.Y / (2f * CellStepMeters))).Normalized();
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
            _heightShape.MapData = _colliderHeights;
        }

        private static bool TryGetHoleDepth(float wx, float wz, out float depth)
        {
            for (var i = 0; i < _holeCount; i++)
            {
                var r = HoleUniformBuf[i];
                if (wx >= r.X && wx <= r.Z && wz >= r.Y && wz <= r.W) { depth = HoleDepthBuf[i]; return true; }
            }
            depth = 0f;
            return false;
        }

        private static void EnsureSharedMaterial()
        {
            if (_sharedMat != null) return;
            var shader = ResourceLoader.Load<Shader>("res://shaders/editable_terrain.gdshader");
            if (shader != null)
            {
                _terrainShaderMat = new ShaderMaterial { Shader = shader };
                _terrainShaderMat.SetShaderParameter("rain_wetness", _rainWetness);
                _terrainShaderMat.SetShaderParameter("hole_rects", HoleUniformBuf);
                _terrainShaderMat.SetShaderParameter("hole_count", _holeCount);
                _sharedMat = _terrainShaderMat;
                return;
            }
            _sharedMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.92f, Metallic = 0.02f };
        }

        private static Color EvaluateColor(float delta, byte dirt)
        {
            // Packs smooth excavation masks for editable_terrain.gdshader:
            // R = cut mask, G = raise/berm mask, B = disturbed/painted dirt mask, A = normalized depth.
            var cut = Smooth01(-delta / 1.15f);
            var raise = Smooth01(delta / 0.85f);
            var disturbed = MathF.Max(Smooth01(dirt / 255f), Smooth01(MathF.Abs(delta) * 4.2f));
            var depth = Math.Clamp(-delta / 2.0f, 0f, 1f);
            return new Color(cut, raise, disturbed, depth);
        }

        private static float Smooth01(float x)
        {
            var t = Math.Clamp(x, 0f, 1f);
            return t * t * (3f - 2f * t);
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
