// GodotDestructionDustAndRubbleVfx.cs — Lane A17: Pooled rising masonry/timber dust puffs
// and grounded rubble scatter chunks for structural damage, wall breaches, and collapses.
// Zero per-frame GC allocations, zero new lights, CastShadow=Off, and inline .SrgbToLinear().

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotDestructionDustAndRubbleVfx
    {
        public const int MaxDustPuffs = 96;
        public const int MaxRubbleChunks = 160;
        private const float GravityMps2 = 15.2f;

        private struct DustPuff
        {
            public bool Active;
            public Vector3 Pos;
            public Vector3 Vel;
            public float StartRadius;
            public float EndRadius;
            public float CurrentRadius;
            public float AgeSec;
            public float MaxAgeSec;
            public Color BaseColor;
        }

        private struct RubbleChunk
        {
            public bool Active;
            public bool Settled;
            public Vector3 Pos;
            public Vector3 Vel;
            public Vector3 Rot;
            public Vector3 Spin;
            public Vector3 Scale;
            public Color Tint;
        }

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color DustWood = new(0.62f, 0.54f, 0.42f);
        private static readonly Color DustBrick = new(0.58f, 0.41f, 0.35f);
        private static readonly Color DustConcrete = new(0.56f, 0.56f, 0.54f);
        private static readonly Color DustMetal = new(0.36f, 0.38f, 0.41f);

        private readonly DustPuff[] _puffs = new DustPuff[MaxDustPuffs];
        private readonly RubbleChunk[] _chunks = new RubbleChunk[MaxRubbleChunks];

        private Func<float, float, float> _sampleGroundY;
        private MultiMesh _dustMm;
        private MultiMesh _rubbleMm;
        private int _puffCursor;
        private int _chunkCursor;
        private bool _dustDirty;
        private bool _rubbleDirty;

        public int ActiveDustPuffCount { get; private set; }
        public int ActiveRubbleChunkCount { get; private set; }
        public int SettledRubbleChunkCount { get; private set; }
        public float MaxDustRadiusSeen { get; private set; }

        public void Initialize(Node3D parent, Func<float, float, float> sampleGroundY)
        {
            _sampleGroundY = sampleGroundY;
            if (parent == null || _dustMm != null) return;

            _dustMm = CreatePool(parent, "DestructionDustPuffsMM", MaxDustPuffs,
                new SphereMesh { Radius = 0.5f, Height = 1.0f, RadialSegments = 8, Rings = 5 }, roughness: 0.96f, metallic: 0f);
            _rubbleMm = CreatePool(parent, "DestructionRubbleScatterMM", MaxRubbleChunks,
                new BoxMesh { Size = Vector3.One }, roughness: 0.92f, metallic: 0.04f);
        }

        public void EmitImpact(Vector3 worldPos, BuildingMaterialKind material, bool breached, bool collapsed)
        {
            var puffCount = collapsed ? 28 : (breached ? 12 : 5);
            var chunkCount = collapsed ? 32 : (breached ? 14 : 6);
            var dustCol = ResolveDustColor(material);
            var rubbleCol = ResolveRubbleColor(material);

            for (var i = 0; i < puffCount; i++)
            {
                var slot = _puffCursor++ % MaxDustPuffs;
                var ang = slot * 2.39996f + i * 0.37f;
                var radial = collapsed ? (1.4f + (i % 5) * 0.95f) : (0.4f + (i % 4) * 0.45f);
                var startR = collapsed ? 0.72f : 0.44f;
                var endR = collapsed ? (3.4f + (i % 4) * 0.42f) : (breached ? 2.45f : 1.35f);
                _puffs[slot] = new DustPuff
                {
                    Active = true,
                    Pos = new Vector3(worldPos.X + MathF.Cos(ang) * radial * 0.45f, worldPos.Y + (i % 3) * 0.35f, worldPos.Z + MathF.Sin(ang) * radial * 0.45f),
                    Vel = new Vector3(MathF.Cos(ang) * radial, (collapsed ? 2.4f : 1.5f) + (i % 4) * 0.45f, MathF.Sin(ang) * radial),
                    StartRadius = startR,
                    EndRadius = endR,
                    CurrentRadius = startR,
                    AgeSec = 0f,
                    MaxAgeSec = collapsed ? 3.4f : (breached ? 2.5f : 1.7f),
                    BaseColor = dustCol
                };
            }
            _dustDirty = true;

            for (var i = 0; i < chunkCount; i++)
            {
                var slot = _chunkCursor++ % MaxRubbleChunks;
                var ang = slot * 2.39996f + i * 0.61f;
                var spd = collapsed ? (3.2f + (i % 5) * 1.15f) : (1.8f + (i % 4) * 0.80f);
                var sx = material == BuildingMaterialKind.WoodFrame ? (0.42f + (i % 3) * 0.22f) : (0.20f + (i % 3) * 0.14f);
                var sy = material == BuildingMaterialKind.WoodFrame ? 0.08f : (0.14f + (i % 3) * 0.09f);
                var sz = material == BuildingMaterialKind.WoodFrame ? 0.14f : (0.18f + (i % 4) * 0.10f);
                var shade = 0.84f + (i % 4) * 0.08f;
                _chunks[slot] = new RubbleChunk
                {
                    Active = true,
                    Settled = false,
                    Pos = new Vector3(worldPos.X + MathF.Cos(ang) * 0.4f, worldPos.Y + 0.35f, worldPos.Z + MathF.Sin(ang) * 0.4f),
                    Vel = new Vector3(MathF.Cos(ang) * spd, (collapsed ? 3.8f : 2.3f) + (i % 3) * 0.85f, MathF.Sin(ang) * spd),
                    Rot = new Vector3(i * 0.4f, ang, i * 0.3f),
                    Spin = new Vector3(4.2f, 2.8f - (i % 2) * 5.2f, 3.6f),
                    Scale = new Vector3(sx, sy, sz),
                    Tint = new Color(rubbleCol.R * shade, rubbleCol.G * shade, rubbleCol.B * shade)
                };
            }
            _rubbleDirty = true;
        }

        public void EmitSplinterDust(Vector3 worldPos, bool isMetal, bool boardSnapped)
        {
            var count = boardSnapped ? 6 : 3;
            var dustCol = isMetal ? DustMetal : DustWood;
            for (var i = 0; i < count; i++)
            {
                var slot = _puffCursor++ % MaxDustPuffs;
                var ang = slot * 2.39996f + i * 0.65f;
                var radial = (boardSnapped ? 0.85f : 0.45f) + (i % 3) * 0.28f;
                _puffs[slot] = new DustPuff
                {
                    Active = true,
                    Pos = new Vector3(worldPos.X + MathF.Cos(ang) * 0.25f, worldPos.Y + (i % 2) * 0.18f, worldPos.Z + MathF.Sin(ang) * 0.25f),
                    Vel = new Vector3(MathF.Cos(ang) * radial, (boardSnapped ? 1.35f : 0.85f) + (i % 2) * 0.30f, MathF.Sin(ang) * radial),
                    StartRadius = boardSnapped ? 0.28f : 0.18f,
                    EndRadius = boardSnapped ? 1.15f : 0.68f,
                    CurrentRadius = boardSnapped ? 0.28f : 0.18f,
                    AgeSec = 0f,
                    MaxAgeSec = boardSnapped ? 1.35f : 0.85f,
                    BaseColor = dustCol
                };
            }
            _dustDirty = true;
        }

        public void Update(float dt)
        {
            if (dt <= 0f) return;
            var stepDt = Math.Clamp(dt, 0.005f, 0.12f);
            StepDustPuffs(stepDt);
            StepRubbleChunks(stepDt);
            if (_dustDirty) { UploadDust(); _dustDirty = false; }
            if (_rubbleDirty) { UploadRubble(); _rubbleDirty = false; }
        }

        public void Clear()
        {
            Array.Clear(_puffs, 0, _puffs.Length);
            Array.Clear(_chunks, 0, _chunks.Length);
            _puffCursor = _chunkCursor = 0;
            ActiveDustPuffCount = ActiveRubbleChunkCount = SettledRubbleChunkCount = 0;
            MaxDustRadiusSeen = 0f;
            _dustDirty = _rubbleDirty = false;
            if (_dustMm != null) _dustMm.VisibleInstanceCount = 0;
            if (_rubbleMm != null) _rubbleMm.VisibleInstanceCount = 0;
        }

        private void StepDustPuffs(float dt)
        {
            var any = false;
            var drag = MathF.Max(0.15f, 1f - dt * 1.45f);
            for (var i = 0; i < _puffs.Length; i++)
            {
                if (!_puffs[i].Active) continue;
                any = true;
                _puffs[i].AgeSec += dt;
                if (_puffs[i].AgeSec >= _puffs[i].MaxAgeSec) { _puffs[i].Active = false; continue; }
                _puffs[i].Vel.X *= drag;
                _puffs[i].Vel.Z *= drag;
                _puffs[i].Vel.Y = MathF.Max(0.35f, _puffs[i].Vel.Y * (1f - dt * 0.55f));
                _puffs[i].Pos += _puffs[i].Vel * dt;
                var t = _puffs[i].AgeSec / _puffs[i].MaxAgeSec;
                var eased = 1f - (1f - t) * (1f - t);
                _puffs[i].CurrentRadius = Mathf.Lerp(_puffs[i].StartRadius, _puffs[i].EndRadius, eased);
                if (_puffs[i].CurrentRadius > MaxDustRadiusSeen) MaxDustRadiusSeen = _puffs[i].CurrentRadius;
            }
            if (any) _dustDirty = true;
        }

        private void StepRubbleChunks(float dt)
        {
            var anyMoved = false;
            for (var i = 0; i < _chunks.Length; i++)
            {
                if (!_chunks[i].Active || _chunks[i].Settled) continue;
                anyMoved = true;
                _chunks[i].Vel.Y -= GravityMps2 * dt;
                _chunks[i].Pos += _chunks[i].Vel * dt;
                _chunks[i].Rot += _chunks[i].Spin * dt;

                var gy = (_sampleGroundY != null ? _sampleGroundY(_chunks[i].Pos.X, _chunks[i].Pos.Z) : 0f) + _chunks[i].Scale.Y * 0.5f;
                if (_chunks[i].Pos.Y <= gy)
                {
                    _chunks[i].Pos.Y = gy;
                    _chunks[i].Vel = new Vector3(_chunks[i].Vel.X * 0.36f, MathF.Abs(_chunks[i].Vel.Y) * 0.22f, _chunks[i].Vel.Z * 0.36f);
                    _chunks[i].Spin *= 0.40f;
                    if (_chunks[i].Vel.Y < 0.42f && (_chunks[i].Vel.X * _chunks[i].Vel.X + _chunks[i].Vel.Z * _chunks[i].Vel.Z) < 0.16f)
                    {
                        _chunks[i].Vel = Vector3.Zero;
                        _chunks[i].Spin = Vector3.Zero;
                        _chunks[i].Rot = new Vector3(0f, _chunks[i].Rot.Y, 0f);
                        _chunks[i].Settled = true;
                    }
                }
            }
            if (anyMoved) _rubbleDirty = true;
        }

        private void UploadDust()
        {
            if (_dustMm == null) return;
            var n = 0;
            for (var i = 0; i < _puffs.Length; i++)
            {
                if (!_puffs[i].Active) continue;
                var p = _puffs[i];
                var fade = Math.Clamp(1f - (p.AgeSec / p.MaxAgeSec), 0.12f, 1f);
                var col = new Color(p.BaseColor.R * (0.65f + 0.35f * fade), p.BaseColor.G * (0.65f + 0.35f * fade), p.BaseColor.B * (0.65f + 0.35f * fade));
                var r = p.CurrentRadius * (0.45f + 0.55f * fade);
                _dustMm.SetInstanceTransform(n, new Transform3D(Basis.FromScale(new Vector3(r * 2f, r * 1.45f, r * 2f)), p.Pos));
                _dustMm.SetInstanceColor(n, col.SrgbToLinear());
                n++;
            }
            ActiveDustPuffCount = n;
            _dustMm.VisibleInstanceCount = n;
        }

        private void UploadRubble()
        {
            if (_rubbleMm == null) return;
            var n = 0;
            var settled = 0;
            for (var i = 0; i < _chunks.Length; i++)
            {
                if (!_chunks[i].Active) continue;
                var c = _chunks[i];
                if (c.Settled) settled++;
                var basis = Basis.FromEuler(c.Rot) * Basis.FromScale(c.Scale);
                _rubbleMm.SetInstanceTransform(n, new Transform3D(basis, c.Pos));
                _rubbleMm.SetInstanceColor(n, c.Tint.SrgbToLinear());
                n++;
            }
            ActiveRubbleChunkCount = n;
            SettledRubbleChunkCount = settled;
            _rubbleMm.VisibleInstanceCount = n;
        }

        private static Color ResolveDustColor(BuildingMaterialKind m) => m switch
        {
            BuildingMaterialKind.WoodFrame => DustWood,
            BuildingMaterialKind.BrickMasonry => DustBrick,
            BuildingMaterialKind.SheetMetal => DustMetal,
            _ => DustConcrete
        };

        private static Color ResolveRubbleColor(BuildingMaterialKind m) => m switch
        {
            BuildingMaterialKind.WoodFrame => new Color(0.42f, 0.31f, 0.21f),
            BuildingMaterialKind.BrickMasonry => new Color(0.46f, 0.25f, 0.20f),
            BuildingMaterialKind.SheetMetal => new Color(0.32f, 0.35f, 0.38f),
            _ => new Color(0.38f, 0.38f, 0.36f)
        };

        private static MultiMesh CreatePool(Node3D parent, string name, int capacity, Mesh mesh, float roughness, float metallic)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic }
            });
            return mm;
        }
    }
}
