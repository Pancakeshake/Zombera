// GodotBaseDebrisChunks.cs — G11 pooled falling timber/masonry rubble when base pieces / destructible walls break.
// Zero-GC pooled MultiMesh. Strict: CastShadow = Off, .SrgbToLinear() inline on every SetInstanceColor, zero GPU locks.
using System;
using Godot;

namespace Zombera.GodotSpike;

public sealed class GodotBaseDebrisChunks
{
    private const int MaxChunks = 96;
    private const int ChunksPerBreak = 12;
    private const float GravityMps2 = 14.8f;
    private const float ChunkLifeSec = 3.2f;

    private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
    // Timber browns then masonry greys — sRGB authoring colours, converted on upload.
    private static readonly Color[] Palette =
    {
        new(0.45f, 0.30f, 0.16f), new(0.38f, 0.24f, 0.12f),
        new(0.55f, 0.53f, 0.50f), new(0.42f, 0.40f, 0.38f),
    };

    private struct Chunk
    {
        public Vector3 Pos, Vel, Euler, Spin, BaseScale;
        public float GroundY, Age, Life;
        public int Color;
        public bool Active;
    }

    private readonly Chunk[] _chunks = new Chunk[MaxChunks];
    private MultiMesh _mm;
    private MultiMeshInstance3D _mmi;
    private int _cursor;
    private uint _rngState = 0x7F3A91C5u;

    public int ActiveChunkCount { get; private set; }
    public int TotalSpawned { get; private set; }

    public void Initialize(Node3D parent)
    {
        if (parent == null || _mm != null) return;
        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            InstanceCount = MaxChunks,
            VisibleInstanceCount = 0,
            Mesh = new BoxMesh { Size = Vector3.One },
        };
        var mat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.82f,
            Metallic = 0.02f,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
        };
        _mmi = new MultiMeshInstance3D
        {
            Multimesh = _mm,
            Name = "BaseDebrisChunks",
            CustomAabb = WorldBoundsAabb,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = mat,
        };
        parent.AddChild(_mmi);
    }

    public void SpawnBurst(Vector3 origin, float groundY)
    {
        for (var i = 0; i < ChunksPerBreak; i++)
        {
            var slot = _cursor;
            _cursor = (_cursor + 1) % MaxChunks;
            var up = 1.4f + NextFloat() * 3.2f;
            var spread = new Vector3((NextFloat() * 2f - 1f) * 2.4f, up, (NextFloat() * 2f - 1f) * 2.4f);
            _chunks[slot] = new Chunk
            {
                Pos = origin + new Vector3((NextFloat() * 2f - 1f) * 0.4f, 0.1f, (NextFloat() * 2f - 1f) * 0.4f),
                Vel = spread,
                Euler = new Vector3(NextFloat() * MathF.Tau, NextFloat() * MathF.Tau, NextFloat() * MathF.Tau),
                Spin = new Vector3(5f + NextFloat() * 9f, 4f + NextFloat() * 11f, 5f + NextFloat() * 9f),
                BaseScale = new Vector3(0.08f + NextFloat() * 0.10f, 0.05f + NextFloat() * 0.07f, 0.11f + NextFloat() * 0.13f),
                GroundY = groundY,
                Age = 0f,
                Life = ChunkLifeSec * (0.74f + NextFloat() * 0.42f),
                Color = (int)(NextFloat() * Palette.Length) % Palette.Length,
                Active = true,
            };
            TotalSpawned++;
        }
        SyncMultiMesh();
    }

    public void Tick(float dt)
    {
        if (dt <= 0f || _mm == null) return;
        var step = Math.Clamp(dt, 0.001f, 0.1f);
        for (var i = 0; i < MaxChunks; i++)
        {
            if (!_chunks[i].Active) continue;
            ref var c = ref _chunks[i];
            c.Age += step;
            if (c.Age >= c.Life) { c.Active = false; continue; }
            c.Vel.Y -= GravityMps2 * step;
            c.Pos += c.Vel * step;
            if (c.Pos.Y <= c.GroundY)
            {
                c.Pos.Y = c.GroundY;
                c.Vel.Y = MathF.Abs(c.Vel.Y) > 0.6f ? -c.Vel.Y * 0.28f : 0f;
                c.Vel.X *= 0.58f;
                c.Vel.Z *= 0.58f;
                c.Spin *= 0.42f;
            }
            c.Euler += c.Spin * step;
        }
        SyncMultiMesh();
    }

    public void Reset()
    {
        for (var i = 0; i < MaxChunks; i++) _chunks[i].Active = false;
        ActiveChunkCount = 0;
        if (_mm != null) _mm.VisibleInstanceCount = 0;
    }

    public void Dispose()
    {
        Reset();
        _mm = null;
        _mmi = null;
    }

    private void SyncMultiMesh()
    {
        if (_mm == null) return;
        var vis = 0;
        for (var i = 0; i < MaxChunks; i++)
        {
            ref var c = ref _chunks[i];
            if (!c.Active) continue;
            var shrink = c.Age > c.Life * 0.75f ? Math.Clamp(1f - (c.Age - c.Life * 0.75f) / (c.Life * 0.25f), 0.05f, 1f) : 1f;
            var rot = Basis.FromEuler(c.Euler) * Basis.FromScale(c.BaseScale * shrink);
            _mm.SetInstanceTransform(vis, new Transform3D(rot, c.Pos));
            _mm.SetInstanceColor(vis, Palette[c.Color].SrgbToLinear());
            vis++;
        }
        ActiveChunkCount = vis;
        _mm.VisibleInstanceCount = vis;
    }

    public bool SelfCheck(Node3D parent)
    {
        Initialize(parent);
        Reset();
        SpawnBurst(new Vector3(2f, 1.5f, -3f), 0f);
        var spawned = ActiveChunkCount == ChunksPerBreak && TotalSpawned >= ChunksPerBreak;
        for (var i = 0; i < 400; i++) Tick(1f / 60f);
        var settled = ActiveChunkCount == 0 && _mm.VisibleInstanceCount == 0;
        return spawned && settled;
    }

    private float NextFloat()
    {
        _rngState ^= _rngState << 13;
        _rngState ^= _rngState >> 17;
        _rngState ^= _rngState << 5;
        return (_rngState & 0x00FFFFFFu) / 16777216f;
    }
}
