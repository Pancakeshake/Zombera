// GodotGlassShatterBurst.cs — Zero-GC pooled sparkling glass-shard shatter burst for G31 [G] window smash.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on every SetInstanceColor call, zero GPU locks.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotGlassShatterBurst
    {
        private const int MaxShards = 128;
        private const int ShardsPerBurst = 18;
        private const float GravityMps2 = 14.8f;
        private const float ShardLifeSec = 2.4f;

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColShardCyan = new(0.74f, 0.90f, 0.98f);
        private static readonly Color ColShardGlint = new(0.96f, 0.99f, 1.00f);
        private static readonly Color ColShardIce = new(0.58f, 0.80f, 0.92f);

        private struct GlassShard
        {
            public Vector3 Pos;
            public Vector3 Vel;
            public Vector3 Euler;
            public Vector3 Spin;
            public Vector3 BaseScale;
            public float GroundY;
            public float Age;
            public float Life;
            public float Phase;
            public bool Active;
        }

        private readonly GlassShard[] _shards = new GlassShard[MaxShards];
        private MultiMesh _shardMm;
        private MultiMeshInstance3D _shardMmi;
        private int _cursor;
        private uint _rngState = 0x51A7E219u;

        public int ActiveShardCount { get; private set; }
        public int TotalShardsSpawned { get; private set; }

        public void Initialize(Node3D parent)
        {
            if (parent == null || _shardMm != null) return;
            _shardMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxShards,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = 0.08f,
                Metallic = 0.20f,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };
            _shardMmi = new MultiMeshInstance3D
            {
                Name = "EnterableGlassShatterShards",
                Multimesh = _shardMm,
                CustomAabb = WorldBoundsAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = mat
            };
            parent.AddChild(_shardMmi);
        }

        public void SpawnBurst(Vector3 origin, Vector3 outwardDir, float windowWidthM, float groundY)
        {
            var fwd = outwardDir.LengthSquared() > 0.001f ? outwardDir.Normalized() : Vector3.Back;
            var right = Vector3.Up.Cross(fwd);
            if (right.LengthSquared() < 0.001f) right = Vector3.Right;
            else right = right.Normalized();

            var halfW = MathF.Max(0.25f, windowWidthM * 0.42f);
            for (var i = 0; i < ShardsPerBurst; i++)
            {
                var slot = _cursor;
                _cursor = (_cursor + 1) % MaxShards;

                var lateral = (NextFloat() * 2f - 1f) * halfW;
                var vert = (NextFloat() * 2f - 1f) * 0.40f;
                var speedOut = 1.6f + NextFloat() * 3.4f;
                var speedSide = (NextFloat() * 2f - 1f) * 1.6f;
                var speedUp = 1.2f + NextFloat() * 2.6f;

                _shards[slot] = new GlassShard
                {
                    Pos = origin + right * lateral + Vector3.Up * vert,
                    Vel = fwd * speedOut + right * speedSide + Vector3.Up * speedUp,
                    Euler = new Vector3(NextFloat() * MathF.Tau, NextFloat() * MathF.Tau, NextFloat() * MathF.Tau),
                    Spin = new Vector3(4f + NextFloat() * 10f, 5f + NextFloat() * 12f, 4f + NextFloat() * 10f),
                    BaseScale = new Vector3(0.05f + NextFloat() * 0.08f, 0.07f + NextFloat() * 0.11f, 0.015f),
                    GroundY = groundY + 0.025f,
                    Age = 0f,
                    Life = ShardLifeSec * (0.72f + NextFloat() * 0.45f),
                    Phase = NextFloat() * MathF.Tau,
                    Active = true
                };
                TotalShardsSpawned++;
            }
            SyncMultiMesh();
        }

        public void Tick(float dt)
        {
            if (dt <= 0f || _shardMm == null) return;
            var step = Math.Clamp(dt, 0.001f, 0.1f);
            var anyActive = false;

            for (var i = 0; i < MaxShards; i++)
            {
                if (!_shards[i].Active) continue;
                var s = _shards[i];
                s.Age += step;
                if (s.Age >= s.Life)
                {
                    s.Active = false;
                    _shards[i] = s;
                    continue;
                }

                s.Vel.Y -= GravityMps2 * step;
                s.Pos += s.Vel * step;
                if (s.Pos.Y <= s.GroundY)
                {
                    s.Pos.Y = s.GroundY;
                    s.Vel.Y = MathF.Abs(s.Vel.Y) > 0.7f ? -s.Vel.Y * 0.30f : 0f;
                    s.Vel.X *= 0.62f;
                    s.Vel.Z *= 0.62f;
                    s.Spin *= 0.45f;
                }
                s.Euler += s.Spin * step;
                _shards[i] = s;
                anyActive = true;
            }

            if (anyActive || ActiveShardCount > 0) SyncMultiMesh();
        }

        public void Reset()
        {
            for (var i = 0; i < MaxShards; i++) _shards[i].Active = false;
            ActiveShardCount = 0;
            if (_shardMm != null) _shardMm.VisibleInstanceCount = 0;
        }

        public void Dispose()
        {
            Reset();
            _shardMm = null;
            _shardMmi = null;
        }

        private void SyncMultiMesh()
        {
            if (_shardMm == null) return;
            var vis = 0;
            for (var i = 0; i < MaxShards; i++)
            {
                if (!_shards[i].Active) continue;
                var s = _shards[i];
                var t = s.Age / MathF.Max(0.1f, s.Life);
                var shrink = t > 0.75f ? Math.Clamp(1f - (t - 0.75f) / 0.25f, 0.05f, 1f) : 1f;
                var sparkle = 0.5f + 0.5f * MathF.Sin(s.Age * 26f + s.Phase);
                var col = sparkle > 0.72f ? ColShardGlint : (sparkle > 0.32f ? ColShardCyan : ColShardIce);

                var rot = Basis.FromEuler(s.Euler) * Basis.FromScale(s.BaseScale * shrink);
                _shardMm.SetInstanceTransform(vis, new Transform3D(rot, s.Pos));
                _shardMm.SetInstanceColor(vis, col.SrgbToLinear());
                vis++;
            }
            ActiveShardCount = vis;
            _shardMm.VisibleInstanceCount = vis;
        }

        private float NextFloat()
        {
            _rngState ^= _rngState << 13;
            _rngState ^= _rngState >> 17;
            _rngState ^= _rngState << 5;
            return (_rngState & 0x00FFFFFFu) / 16777216f;
        }
    }
}
