// GodotCombatVisualBridge.ImpactJuice.cs — Lane A21 pooled zero-GC metallic/bone melee impact
// spark bursts (CastShadow = Off, .SrgbToLinear() inline) + deterministic 1 -> 2 -> 3 melee combo
// cadence tracker with finisher impulse & expiry reset.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct MeleeComboHitInfo
    {
        public readonly int ComboStep;         // 1, 2, or 3 (finisher)
        public readonly float DamageMult;      // 1.00 -> 1.18 -> 1.48
        public readonly float HitImpulseMps;   // 2.4 -> 3.6 -> 6.2
        public readonly bool IsFinisher;

        public MeleeComboHitInfo(int step, float dmgMult, float impulseMps, bool isFinisher)
        {
            ComboStep = step; DamageMult = dmgMult; HitImpulseMps = impulseMps; IsFinisher = isFinisher;
        }
    }

    public sealed class MeleeComboCadenceTracker
    {
        public const float ComboWindowSec = 1.65f;
        public const int MaxComboStep = 3;

        private int _step;
        private float _windowRemainingSec;

        public int CurrentStep => _step;
        public float WindowRemainingSec => _windowRemainingSec;
        public float CurrentMultiplier => StepDamageMultiplier(_step);

        public void Tick(float dt)
        {
            if (_windowRemainingSec <= 0f) return;
            _windowRemainingSec = MathF.Max(0f, _windowRemainingSec - MathF.Max(0f, dt));
            if (_windowRemainingSec <= 0f) _step = 0;
        }

        public MeleeComboHitInfo RegisterHit()
        {
            var next = _windowRemainingSec > 0f ? (_step % MaxComboStep) + 1 : 1;
            _step = next;
            var isFinisher = next == MaxComboStep;
            _windowRemainingSec = isFinisher ? 0.55f : ComboWindowSec;
            return new MeleeComboHitInfo(next, StepDamageMultiplier(next), StepHitImpulse(next), isFinisher);
        }

        public void Reset() { _step = 0; _windowRemainingSec = 0f; }

        public static float StepDamageMultiplier(int step) => step switch
        {
            2 => 1.18f,
            3 => 1.48f,
            _ => 1.00f
        };

        public static float StepHitImpulse(int step) => step switch
        {
            2 => 3.6f,
            3 => 6.2f,
            _ => 2.4f
        };
    }

    public sealed partial class GodotCombatVisualBridge
    {
        public const int MaxMeleeSparks = 64;

        private struct MeleeSparkParticle
        {
            public bool Active;
            public Vector3 Pos, Vel;
            public float AgeSec, MaxAgeSec, Scale;
            public Color Color;
        }

        private static readonly Aabb SparkWorldAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColMetalSparkHot = new(1.00f, 0.94f, 0.62f, 1.00f);
        private static readonly Color ColMetalSparkAmber = new(1.00f, 0.58f, 0.16f, 0.94f);
        private static readonly Color ColBoneChip = new(0.92f, 0.87f, 0.74f, 0.92f);
        private static readonly Color ColFinisherCrimson = new(0.96f, 0.22f, 0.26f, 0.96f);

        private readonly MeleeSparkParticle[] _meleeSparks = new MeleeSparkParticle[MaxMeleeSparks];
        private readonly MeleeComboCadenceTracker _comboTracker = new();
        private MultiMesh _meleeSparkMm;
        private int _meleeSparkCursor;
        private float _lastHitImpulseMps;

        public int ActiveMeleeSparkCount { get; private set; }
        public int CurrentComboStep => _comboTracker.CurrentStep;
        public float CurrentComboMultiplier => _comboTracker.CurrentMultiplier;
        public float LastHitImpulseMps => _lastHitImpulseMps;

        private void InitializeMeleeImpactJuice()
        {
            if (_combatRoot == null || _meleeSparkMm != null) return;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxMeleeSparks,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = new Vector3(0.024f, 0.024f, 0.18f) }
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), SparkWorldAabb);
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            _combatRoot.AddChild(new MultiMeshInstance3D
            {
                Name = "CombatMeleeImpactSparksMM",
                Multimesh = mm,
                CustomAabb = SparkWorldAabb,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            _meleeSparkMm = mm;
        }

        public MeleeComboHitInfo TriggerMeleeImpactJuice(Vector3 hitPos, Vector3 awayDir, bool metallicHit)
        {
            var info = _comboTracker.RegisterHit();
            _lastHitImpulseMps = info.HitImpulseMps;
            var dir = awayDir.LengthSquared() > 1e-4f ? awayDir.Normalized() : Vector3.Right;
            var burstCount = info.IsFinisher ? 14 : (info.ComboStep == 2 ? 9 : 6);

            for (var i = 0; i < burstCount; i++)
            {
                var spreadYaw = (i - (burstCount - 1) * 0.5f) * 0.34f + (_meleeSparkCursor % 5) * 0.08f;
                var launchDir = dir.Rotated(Vector3.Up, spreadYaw);
                var speed = (info.IsFinisher ? 5.8f : 3.8f) + (i % 4) * 1.15f;
                var lift = (info.IsFinisher ? 3.2f : 1.9f) + (i % 3) * 0.9f;
                var col = ResolveSparkColor(metallicHit, info.IsFinisher, i);
                var sc = info.IsFinisher ? 1.25f : 0.92f;
                SpawnMeleeSpark(hitPos, new Vector3(launchDir.X * speed, lift, launchDir.Z * speed), info.IsFinisher ? 0.34f : 0.24f, sc, col);
            }

            return info;
        }

        private void StepMeleeImpactJuice(float dt)
        {
            _comboTracker.Tick(dt);
            if (_meleeSparkMm == null) return;

            var vis = 0;
            for (var i = 0; i < MaxMeleeSparks; i++)
            {
                ref var s = ref _meleeSparks[i];
                if (!s.Active) continue;
                s.AgeSec += dt;
                if (s.AgeSec >= s.MaxAgeSec) { s.Active = false; continue; }

                s.Vel.Y -= 11.5f * dt;
                s.Pos += s.Vel * dt;
                var groundY = (_terrain?.Sample(s.Pos.X, s.Pos.Z) ?? 0f) + 0.03f;
                if (s.Pos.Y < groundY)
                {
                    s.Pos.Y = groundY;
                    s.Vel.Y = MathF.Abs(s.Vel.Y) * 0.30f;
                    s.Vel.X *= 0.65f;
                    s.Vel.Z *= 0.65f;
                }

                var fade = 1f - Math.Clamp(s.AgeSec / MathF.Max(0.05f, s.MaxAgeSec), 0f, 1f);
                var lookDir = s.Vel.LengthSquared() > 0.04f ? s.Vel.Normalized() : Vector3.Up;
                var look = Basis.LookingAt(lookDir, MathF.Abs(lookDir.Y) > 0.92f ? Vector3.Right : Vector3.Up);
                var c = new Color(s.Color.R * fade, s.Color.G * fade, s.Color.B * fade, fade);
                _meleeSparkMm.SetInstanceTransform(vis, new Transform3D(look * Basis.FromScale(Vector3.One * s.Scale), s.Pos));
                _meleeSparkMm.SetInstanceColor(vis++, c.SrgbToLinear());
            }

            ActiveMeleeSparkCount = vis;
            _meleeSparkMm.VisibleInstanceCount = vis;
        }

        private void SpawnMeleeSpark(Vector3 pos, Vector3 vel, float maxAgeSec, float scale, Color col)
        {
            _meleeSparks[_meleeSparkCursor] = new MeleeSparkParticle
            {
                Active = true, Pos = pos, Vel = vel, AgeSec = 0f, MaxAgeSec = maxAgeSec, Scale = scale, Color = col
            };
            _meleeSparkCursor = (_meleeSparkCursor + 1) % MaxMeleeSparks;
        }

        private static Color ResolveSparkColor(bool metallic, bool isFinisher, int idx)
        {
            if (isFinisher && (idx % 3 == 0)) return ColFinisherCrimson;
            if (metallic) return (idx & 1) == 0 ? ColMetalSparkHot : ColMetalSparkAmber;
            return (idx & 1) == 0 ? ColBoneChip : ColMetalSparkAmber;
        }
    }
}
