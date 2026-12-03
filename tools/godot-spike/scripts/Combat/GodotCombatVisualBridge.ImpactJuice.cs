// GodotCombatVisualBridge.ImpactJuice.cs — Pooled zero-GC melee radial slash-impact sparks
// + fine arterial mist droplets, batched 1-draw-call showcase blood puddles & impact flecks
// (CastShadow = Off, .SrgbToLinear() inline), curved katana showcase slash ribbon, and
// deterministic 1 -> 2 -> 3 melee combo cadence tracker.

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
        { ComboStep = step; DamageMult = dmgMult; HitImpulseMps = impulseMps; IsFinisher = isFinisher; }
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
        public static float StepDamageMultiplier(int step) => step == 2 ? 1.18f : (step == 3 ? 1.48f : 1.00f);
        public static float StepHitImpulse(int step) => step == 2 ? 3.6f : (step == 3 ? 6.2f : 2.4f);
    }

    public sealed partial class GodotCombatVisualBridge
    {
        public const int MaxMeleeSparks = 64;
        public const int MaxMeleeMist = 96;
        private const int MaxShowcaseBloodPuddles = 20;
        private const int MaxShowcaseFlecks = 32;

        private struct MeleeSparkParticle
        {
            public bool Active;
            public Vector3 Pos, Vel;
            public float AgeSec, MaxAgeSec, Scale;
            public Color Color;
        }

        private static readonly Aabb SparkWorldAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColMetalSparkHot = new(1.00f, 0.94f, 0.68f, 0.96f);
        private static readonly Color ColMetalSparkAmber = new(0.98f, 0.62f, 0.20f, 0.90f);
        private static readonly Color ColBoneChip = new(0.90f, 0.85f, 0.72f, 0.88f);
        private static readonly Color ColFinisherCrimson = new(0.92f, 0.22f, 0.24f, 0.92f);
        private static readonly Color ColMistArterial = new(0.42f, 0.045f, 0.052f, 0.86f);
        private static readonly Color ColEntryBlood = new(0.82f, 0.07f, 0.08f, 0.96f);
        private static readonly Color ColMistDark = new(0.24f, 0.028f, 0.034f, 0.80f);
        private static readonly Color ColGroundBlood = new(0.20f, 0.028f, 0.034f, 1.00f);

        private readonly MeleeSparkParticle[] _meleeSparks = new MeleeSparkParticle[MaxMeleeSparks];
        private readonly MeleeSparkParticle[] _meleeMist = new MeleeSparkParticle[MaxMeleeMist];
        private readonly MeleeComboCadenceTracker _comboTracker = new();
        private MultiMesh _meleeSparkMm;
        private MultiMesh _meleeMistMm;
        private MultiMesh _showcaseBloodMm;
        private MultiMesh _showcaseFleckMm;
        private Node _cachedVehiclesNode;
        private int _meleeSparkCursor;
        private int _meleeMistCursor;
        private float _lastHitImpulseMps;

        public int ActiveMeleeSparkCount { get; private set; }
        public int ActiveMeleeMistCount { get; private set; }
        public int CurrentComboStep => _comboTracker.CurrentStep;
        public float CurrentComboMultiplier => _comboTracker.CurrentMultiplier;
        public float LastHitImpulseMps => _lastHitImpulseMps;

        private void InitializeMeleeImpactJuice()
        {
            if (_combatRoot == null || _meleeSparkMm != null) return;
            _meleeSparkMm = CreateImpactParticleBatch("CombatMeleeImpactSparksMM", MaxMeleeSparks, new BoxMesh { Size = new Vector3(0.014f, 0.014f, 0.13f) }, true, true);
            _meleeMistMm = CreateImpactParticleBatch("CombatMeleeBloodMistMM", MaxMeleeMist, new SphereMesh { Radius = 0.013f, Height = 0.026f, RadialSegments = 6, Rings = 3 }, false, false);
            _showcaseBloodMm = CreateImpactParticleBatch("ShowcaseBloodPuddlesMM", MaxShowcaseBloodPuddles, GD.Load<PlaneMesh>(GodotBloodSplatter.MeshPath), false, false);
            _showcaseFleckMm = CreateImpactParticleBatch("ShowcaseImpactFlecksMM", MaxShowcaseFlecks, new BoxMesh { Size = Vector3.One }, false, true);
            InitializeShowcaseContactShadows();
        }

        private MultiMesh CreateImpactParticleBatch(string name, int capacity, Mesh mesh, bool additive, bool unshaded)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), SparkWorldAabb);
            var mat = (mesh as PrimitiveMesh)?.Material ?? new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, Roughness = unshaded ? 1f : 0.34f, Metallic = unshaded ? 0f : 0.04f,
                ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
                Transparency = unshaded ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
                BlendMode = additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
                DepthDrawMode = unshaded ? BaseMaterial3D.DepthDrawModeEnum.Disabled : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
                CullMode = unshaded ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back
            };
            _combatRoot.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CustomAabb = SparkWorldAabb, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        public MeleeComboHitInfo TriggerMeleeImpactJuice(Vector3 hitPos, Vector3 awayDir, bool metallicHit) =>
            TriggerMeleeImpactJuice(hitPos, awayDir, metallicHit, Vector3.Zero);

        public MeleeComboHitInfo TriggerMeleeImpactJuice(Vector3 hitPos, Vector3 awayDir, bool metallicHit, Vector3 slashDir)
        {
            var info = _comboTracker.RegisterHit();
            _lastHitImpulseMps = info.HitImpulseMps;
            var dir = awayDir.LengthSquared() > 1e-4f ? awayDir.Normalized() : Vector3.Right;
            var hasSlash = slashDir.LengthSquared() > 1e-4f;
            var tangent = hasSlash ? slashDir.Normalized() : new Vector3(-dir.Z, 0f, dir.X);
            var sparkBase = hasSlash ? (dir * 0.65f + tangent * 0.35f).Normalized() : dir;
            var burstCount = info.IsFinisher ? 12 : (info.ComboStep == 2 ? 8 : 6);
            for (var i = 0; i < burstCount; i++)
            {
                var spreadYaw = (i - (burstCount - 1) * 0.5f) * 0.34f + (_meleeSparkCursor % 5) * 0.07f;
                var launchDir = sparkBase.Rotated(Vector3.Up, spreadYaw);
                var speed = (info.IsFinisher ? 4.4f : 2.9f) + (i % 4) * 0.75f;
                var lift = (info.IsFinisher ? 1.8f : 1.0f) + (i % 3) * 0.45f;
                var col = ResolveSparkColor(metallicHit, info.IsFinisher, i);
                var sc = (info.IsFinisher ? 1.05f : 0.78f) * (0.75f + (i % 3) * 0.18f);
                SpawnMeleeSpark(hitPos, new Vector3(launchDir.X * speed, lift, launchDir.Z * speed), info.IsFinisher ? 0.28f : 0.20f, sc, col);
            }
            EmitRadialSlashMist(hitPos, tangent, dir, info.IsFinisher ? 10 : 7);
            return info;
        }

        private void TriggerShowcaseSlashImpact(Vector3 contactPos, Vector3 slashTangent, Vector3 awayDir)
        {
            var dir = awayDir.LengthSquared() > 1e-4f ? awayDir.Normalized() : Vector3.Right;
            var tan = slashTangent.LengthSquared() > 1e-4f ? slashTangent.Normalized() : new Vector3(-dir.Z, 0f, dir.X);

            for (var i = 0; i < 6; i++)
            {
                var fan = (i - 2.5f) * 0.28f + ((_meleeSparkCursor % 3) - 1) * 0.09f;
                var outDir = (tan * MathF.Cos(fan) + dir * (0.55f + 0.35f * MathF.Sin(fan))).Normalized();
                var speed = 1.45f + (i % 4) * 0.52f;
                var lift = -0.18f + (i % 3) * 0.32f;
                var sc = 0.55f + (i % 3) * 0.22f;
                var jitter = tan * ((i - 2.5f) * 0.025f) + new Vector3(0f, (i % 2 == 0 ? 0.02f : -0.02f), 0f);
                SpawnMeleeSpark(contactPos + jitter, new Vector3(outDir.X * speed, lift, outDir.Z * speed), 0.16f + (i % 3) * 0.04f, sc, (i & 1) == 0 ? ColMetalSparkHot : ColMetalSparkAmber);
            }
            EmitRadialSlashMist(contactPos, tan, dir, 9);
        }

        private void TriggerShowcaseSpearImpact(Vector3 contactPos, Vector3 spearAxis)
        {
            var dir = spearAxis.LengthSquared() > 1e-4f ? spearAxis.Normalized() : Vector3.Right;
            var side = (Mathf.Abs(dir.Y) < 0.92f ? Vector3.Up : Vector3.Right).Cross(dir).Normalized();
            for (var i = 0; i < 4; i++)
            {
                var ang = i * 1.5708f + 0.42f;
                var outDir = (side * MathF.Cos(ang) + Vector3.Up * (0.35f + 0.45f * MathF.Sin(ang)) - dir * 0.42f).Normalized();
                SpawnMeleeSpark(contactPos + outDir * 0.03f, outDir * (1.35f + (i & 1) * 0.45f), 0.15f, 0.72f, (i & 1) == 0 ? ColMetalSparkHot : ColMetalSparkAmber);
            }
            EmitRadialSlashMist(contactPos, side, dir, 5);
        }

        private void EmitRadialSlashMist(Vector3 contactPos, Vector3 tangent, Vector3 awayDir, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var u = (i + 0.5f) / MathF.Max(1f, count) - 0.5f;
                var yaw = u * 1.45f + (((_meleeMistCursor * 17 + i * 31) & 7) - 3.5f) * 0.08f;
                var outDir = (awayDir * 0.72f + tangent * (MathF.Sin(yaw) * 0.95f)).Normalized();
                var speed = 1.15f + ((i * 5 + _meleeMistCursor) % 5) * 0.42f;
                var lift = -0.25f + (i % 4) * 0.26f;
                var sc = 0.48f + ((i * 3 + _meleeMistCursor) % 4) * 0.22f;
                var offset = tangent * (u * 0.10f) + new Vector3(0f, ((i % 3) - 1) * 0.03f, 0f);
                var col = (i & 1) == 0 ? ColMistArterial : ColMistDark;
                SpawnMeleeMist(contactPos + offset, new Vector3(outDir.X * speed, lift, outDir.Z * speed), 0.15f + (i % 4) * 0.035f, sc, col);
            }
        }

        private void ClearMeleeImpactJuice()
        {
            Array.Clear(_meleeSparks, 0, MaxMeleeSparks); Array.Clear(_meleeMist, 0, MaxMeleeMist);
            ActiveMeleeSparkCount = 0; ActiveMeleeMistCount = 0;
            if (_meleeSparkMm != null) _meleeSparkMm.VisibleInstanceCount = 0;
            if (_meleeMistMm != null) _meleeMistMm.VisibleInstanceCount = 0;
            if (_showcaseBloodMm != null) _showcaseBloodMm.VisibleInstanceCount = 0;
            if (_showcaseFleckMm != null) _showcaseFleckMm.VisibleInstanceCount = 0;
            if (_showcaseShadowMm != null) _showcaseShadowMm.VisibleInstanceCount = 0;
        }

        private void StepMeleeImpactJuice(float dt)
        {
            _comboTracker.Tick(dt);
            ActiveMeleeSparkCount = StepParticlePool(_meleeSparks, _meleeSparkMm, dt, gravity: 7.5f, bounce: 0.25f);
            ActiveMeleeMistCount = StepParticlePool(_meleeMist, _meleeMistMm, dt, gravity: 5.2f, bounce: 0.05f, stretchPerMps: 0.32f);
        }

        private int StepParticlePool(MeleeSparkParticle[] pool, MultiMesh mm, float dt, float gravity, float bounce, float stretchPerMps = 0f)
        {
            if (mm == null) return 0;
            var vis = 0;
            for (var i = 0; i < pool.Length; i++)
            {
                ref var s = ref pool[i];
                if (!s.Active) continue;
                s.AgeSec += dt;
                if (s.AgeSec >= s.MaxAgeSec) { s.Active = false; continue; }

                s.Vel.Y -= gravity * dt;
                s.Pos += s.Vel * dt;
                var groundY = (_terrain?.Sample(s.Pos.X, s.Pos.Z) ?? 0f) + 0.025f;
                if (s.Pos.Y < groundY)
                {
                    s.Pos.Y = groundY;
                    s.Vel.Y = MathF.Abs(s.Vel.Y) * bounce;
                    s.Vel.X *= 0.55f;
                    s.Vel.Z *= 0.55f;
                }

                var fade = 1f - Math.Clamp(s.AgeSec / MathF.Max(0.05f, s.MaxAgeSec), 0f, 1f);
                var lookDir = s.Vel.LengthSquared() > 0.04f ? s.Vel.Normalized() : Vector3.Right;
                var look = Basis.LookingAt(lookDir, MathF.Abs(lookDir.Y) > 0.92f ? Vector3.Right : Vector3.Up);
                var c = new Color(s.Color.R * (0.45f + 0.55f * fade), s.Color.G * (0.45f + 0.55f * fade), s.Color.B * (0.45f + 0.55f * fade), s.Color.A * fade);
                var axes = new Vector3(1f, 1f, 1f + Mathf.Min(1.4f, s.Vel.Length() * stretchPerMps));
                mm.SetInstanceTransform(vis, new Transform3D(look * Basis.FromScale(axes * (s.Scale * (0.55f + 0.45f * fade))), s.Pos));
                mm.SetInstanceColor(vis++, c.SrgbToLinear());
            }
            mm.VisibleInstanceCount = vis;
            return vis;
        }

        private void SpawnMeleeSpark(Vector3 pos, Vector3 vel, float maxAgeSec, float scale, Color col)
        {
            _meleeSparks[_meleeSparkCursor] = new MeleeSparkParticle { Active = true, Pos = pos, Vel = vel, AgeSec = 0f, MaxAgeSec = maxAgeSec, Scale = scale, Color = col };
            _meleeSparkCursor = (_meleeSparkCursor + 1) % MaxMeleeSparks;
        }

        private void SpawnMeleeMist(Vector3 pos, Vector3 vel, float maxAgeSec, float scale, Color col)
        {
            _meleeMist[_meleeMistCursor] = new MeleeSparkParticle { Active = true, Pos = pos, Vel = vel, AgeSec = 0f, MaxAgeSec = maxAgeSec, Scale = scale, Color = col };
            _meleeMistCursor = (_meleeMistCursor + 1) % MaxMeleeMist;
        }

        private static Color ResolveSparkColor(bool metallic, bool isFinisher, int idx)
        {
            if (isFinisher && (idx % 3 == 0)) return ColFinisherCrimson;
            if (metallic) return (idx & 1) == 0 ? ColMetalSparkHot : ColMetalSparkAmber;
            return (idx & 1) == 0 ? ColBoneChip : ColMetalSparkAmber;
        }

        private void UploadBatchedShowcaseBlood(Vector3 posA, Vector3 posB, Vector3 posSupine)
        {
            if (_showcaseBloodMm == null) return;
            var vis = 0;
            AppendBloodCluster(ref vis, posA, isSupine: false, yaw: -0.35f);
            AppendBloodCluster(ref vis, posB, isSupine: false, yaw: 0.48f);
            AppendBloodCluster(ref vis, posSupine, isSupine: true, yaw: 0.42f);
            _showcaseBloodMm.VisibleInstanceCount = vis;
        }

        private void AppendBloodCluster(ref int vis, Vector3 worldPos, bool isSupine, float yaw)
        {
            var mainScale = isSupine ? 0.84f : 0.44f;
            var baseRot = Basis.FromEuler(new Vector3(0f, yaw, 0f));
            PlaceGroundBloodDisc(ref vis, worldPos.X, worldPos.Z, worldPos.Y, yaw, mainScale * 1.24f, mainScale * 0.80f, 0.011f);
            var drops = isSupine
                ? new[] { new Vector3(-0.30f, 0f, 0.18f), new Vector3(0.32f, 0f, -0.14f), new Vector3(0.14f, 0f, 0.28f) }
                : new[] { new Vector3(-0.22f, 0f, 0.12f), new Vector3(0.24f, 0f, 0.14f), new Vector3(-0.12f, 0f, -0.19f), new Vector3(0.16f, 0f, -0.16f) };
            for (var i = 0; i < drops.Length && vis < MaxShowcaseBloodPuddles; i++)
            {
                var dp = worldPos + baseRot * drops[i];
                var ds = 0.13f + (i % 2) * 0.055f;
                PlaceGroundBloodDisc(ref vis, dp.X, dp.Z, worldPos.Y, yaw + i * 1.1f, ds * 1.32f, ds * 0.76f, 0.009f);
            }
        }

        private void PlaceGroundBloodDisc(ref int vis, float x, float z, float fallbackY, float yaw, float radX, float radZ, float yBoost)
        {
            if (vis >= MaxShowcaseBloodPuddles) return;
            var rx = MathF.Max(0.16f, radX * 0.56f); var rz = MathF.Max(0.16f, radZ * 0.56f);
            var yC = SampleWalkableY(x, z, fallbackY);
            var yPx = SampleWalkableY(x + rx, z, yC); var yNx = SampleWalkableY(x - rx, z, yC);
            var yPz = SampleWalkableY(x, z + rz, yC); var yNz = SampleWalkableY(x, z - rz, yC);
            var sx = Math.Clamp((yPx - yNx) / (2f * rx), -0.08f, 0.08f); var sz = Math.Clamp((yPz - yNz) / (2f * rz), -0.08f, 0.08f);
            var up = new Vector3(-sx, 1f, -sz).Normalized();
            var fwd = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
            var right = up.Cross(fwd).Normalized(); fwd = right.Cross(up).Normalized();
            var baseY = MathF.Max(yC, MathF.Min(yC + 0.055f, MathF.Max(MathF.Max(yPx, yNx), MathF.Max(yPz, yNz))));
            _showcaseBloodMm.SetInstanceTransform(vis, new Transform3D(new Basis(right * radX, up, fwd * radZ), new Vector3(x, baseY + yBoost, z)));
            _showcaseBloodMm.SetInstanceColor(vis++, ColGroundBlood.SrgbToLinear());
        }

        private void UploadBatchedShowcaseImpactFlecks(Vector3 katanaPos, Vector3 katanaTan, Vector3 spearPos, Vector3 spearDir)
        {
            if (_showcaseFleckMm == null) return;
            var vis = 0;
            AppendImpactFleckBurst(ref vis, katanaPos, katanaTan, isSpear: false);
            AppendImpactFleckBurst(ref vis, spearPos, spearDir, isSpear: true);
            _showcaseFleckMm.VisibleInstanceCount = vis;
        }

        private void AppendImpactFleckBurst(ref int vis, Vector3 origin, Vector3 dir, bool isSpear)
        {
            var up = dir.LengthSquared() > 1e-4f ? dir.Normalized() : Vector3.Right;
            var refVec = Mathf.Abs(up.Y) < 0.92f ? Vector3.Up : Vector3.Right;
            var side = refVec.Cross(up).Normalized();
            var fwd = up.Cross(side).Normalized();
            var frame = new Basis(side, up, fwd);

            if (isSpear) { AppendSpearEntryImpactCue(ref vis, origin, frame); return; }
            for (var i = 0; i < 5 && vis < MaxShowcaseFlecks; i++)
            {
                var u = (i - 2f) * 0.045f;
                var local = new Vector3(u * 1.4f, 0.02f + (i % 3) * 0.025f, ((i & 1) == 0 ? 1f : -1f) * 0.035f);
                var rot = frame * Basis.FromEuler(new Vector3(0.35f * (i - 2), i * 0.85f, 1.15f + (i % 3) * 0.24f));
                var sc = new Vector3(0.012f + (i % 2) * 0.005f, 0.042f + (i % 3) * 0.016f, 0.012f);
                _showcaseFleckMm.SetInstanceTransform(vis, new Transform3D(rot * Basis.FromScale(sc), origin + frame * local));
                _showcaseFleckMm.SetInstanceColor(vis++, ColMistArterial.SrgbToLinear());
            }
            for (var i = 0; i < 6 && vis < MaxShowcaseFlecks; i++)
            {
                var ang = (i - 2.5f) * 0.56f;
                var local = new Vector3(MathF.Cos(ang) * 0.065f, 0.015f * ((i & 1) == 0 ? 1f : -1f), MathF.Sin(ang) * 0.055f);
                var rot = frame * Basis.FromEuler(new Vector3(0.24f * ang, ang, 1.32f + ang * 0.42f));
                var sc = new Vector3(0.010f, 0.115f + (i % 2) * 0.036f, 0.010f);
                _showcaseFleckMm.SetInstanceTransform(vis, new Transform3D(rot * Basis.FromScale(sc), origin + frame * local));
                _showcaseFleckMm.SetInstanceColor(vis++, ((i & 1) == 0 ? ColMetalSparkHot : ColMetalSparkAmber).SrgbToLinear());
            }
        }

        private void AppendSpearEntryImpactCue(ref int vis, Vector3 origin, Basis frame)
        {
            // Crisp warm-gold/white 2-blade impact flash star right at sternum entry (unmistakable point-of-contact!).
            for (var b = 0; b < 2 && vis < MaxShowcaseFlecks; b++)
            {
                var rot = frame * Basis.FromEuler(new Vector3(0f, b * 1.5708f + 0.7854f, 0.7854f));
                var sc = b == 0 ? new Vector3(0.026f, 0.140f, 0.026f) : new Vector3(0.140f, 0.026f, 0.026f);
                _showcaseFleckMm.SetInstanceTransform(vis, new Transform3D(rot * Basis.FromScale(sc), origin));
                _showcaseFleckMm.SetInstanceColor(vis++, ColMetalSparkHot.SrgbToLinear());
            }
            // 6 radiating bright amber/white spark streaks fanning outward around the chest entry rim.
            for (var i = 0; i < 6 && vis < MaxShowcaseFlecks; i++)
            {
                var ang = i * (MathF.Tau / 6f) + 0.26f;
                var rad = 0.072f + (i & 1) * 0.024f;
                var local = new Vector3(MathF.Cos(ang) * rad, -0.012f + (i % 3) * 0.018f, MathF.Sin(ang) * rad);
                var rot = frame * Basis.FromEuler(new Vector3(MathF.Sin(ang) * 0.75f, ang, 1.40f));
                var sc = new Vector3(0.014f, 0.125f + (i & 1) * 0.042f, 0.014f);
                _showcaseFleckMm.SetInstanceTransform(vis, new Transform3D(rot * Basis.FromScale(sc), origin + frame * local));
                _showcaseFleckMm.SetInstanceColor(vis++, ((i & 1) == 0 ? ColMetalSparkHot : ColMetalSparkAmber).SrgbToLinear());
            }
            // 6 tight bright crimson blood-entry spray droplets contrasting sharply against the dark plaid coat.
            for (var i = 0; i < 6 && vis < MaxShowcaseFlecks; i++)
            {
                var ang = i * (MathF.Tau / 6f) + 0.62f;
                var rad = 0.052f + (i % 3) * 0.022f;
                var local = new Vector3(MathF.Cos(ang) * rad, 0.020f + (i % 3) * 0.028f, MathF.Sin(ang) * rad);
                var rot = frame * Basis.FromEuler(new Vector3(0.42f * (i - 2), ang, 1.05f));
                var sc = new Vector3(0.018f + (i & 1) * 0.006f, 0.058f + (i % 3) * 0.018f, 0.018f);
                _showcaseFleckMm.SetInstanceTransform(vis, new Transform3D(rot * Basis.FromScale(sc), origin + frame * local));
                _showcaseFleckMm.SetInstanceColor(vis++, ColEntryBlood.SrgbToLinear());
            }
        }

        private static Vector3 ResolvePolearmHandWorldPos(Skeleton3D skel, Vector3 targetWorld, Vector3 fallbackWorld)
        {
            if (skel == null || !skel.IsInsideTree()) return fallbackWorld;
            var rIdx = skel.FindBone("RightHand"); var lIdx = skel.FindBone("LeftHand");
            if (rIdx < 0 && lIdx < 0) return fallbackWorld;
            var xf = skel.GlobalTransform;
            var rPos = rIdx >= 0 ? xf * skel.GetBoneGlobalPose(rIdx).Origin : fallbackWorld;
            var lPos = lIdx >= 0 ? xf * skel.GetBoneGlobalPose(lIdx).Origin : fallbackWorld;
            var lead = (rIdx >= 0 && lIdx >= 0) ? (rPos.DistanceSquaredTo(targetWorld) <= lPos.DistanceSquaredTo(targetWorld) ? rPos : lPos) : (rIdx >= 0 ? rPos : lPos);
            var grip = lead + new Vector3(0f, -0.085f, 0f); // seat shaft cleanly through the closed forward fist palm center (below wrist joint)
            var delta = grip - fallbackWorld;
            return delta.LengthSquared() > 0.85f * 0.85f ? fallbackWorld + delta.Normalized() * 0.85f : grip;
        }

        private void RebuildKatanaShowcaseArc(Vector3 hiltPos, Vector3 bladeDir, Vector3 contactPos, float phase01)
        {
            if (_swingRibbonMesh == null) return;
            _swingRibbonMesh.ClearSurfaces();
            // Sweep a sleek curved metallic-white -> crimson-edged diagonal forehand arc across open air directly INTO contactPos!
            var bladeSpan = Math.Clamp((contactPos - hiltPos).Length() + 0.03f, 0.66f, 0.90f);
            var sweepRad = 0.78f + 0.08f * Mathf.Sin(phase01 * Mathf.Tau);

            _swingRibbonMesh.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
            const int segs = 10;
            for (var i = 0; i <= segs; i++)
            {
                var u = i / (float)segs;
                var inv = 1f - u;
                // Positive rotation around +Y sweeps from hero's foreground-right forehand side cleanly INTO contactPos at u=1.
                var dir = bladeDir.Rotated(Vector3.Up, sweepRad * inv);
                var yArc = new Vector3(0f, 0.22f * inv * inv, 0f);
                var outer = hiltPos + dir * bladeSpan + yArc;
                var width = 0.014f + 0.14f * MathF.Sin(u * MathF.PI * 0.85f);
                var inner = hiltPos + dir * MathF.Max(0.22f, bladeSpan - width) + yArc * 0.75f;
                var tailFade = u * u;
                var tipHot = MathF.Max(0f, (u - 0.62f) / 0.38f);
                var outerCol = new Color(
                    Mathf.Lerp(0.94f, 1.00f, tipHot),
                    Mathf.Lerp(0.96f, 0.45f, tipHot),
                    Mathf.Lerp(1.00f, 0.22f, tipHot),
                    0.58f * tailFade);
                var innerCol = new Color(0.94f, 0.22f, 0.20f, 0.12f * tailFade);
                _swingRibbonMesh.SurfaceSetColor(innerCol);
                _swingRibbonMesh.SurfaceAddVertex(inner);
                _swingRibbonMesh.SurfaceSetColor(outerCol);
                _swingRibbonMesh.SurfaceAddVertex(outer);
            }
            _swingRibbonMesh.SurfaceEnd();
        }

        // Substantial warm-oak & brushed-steel leaf spear (local Y=-0.44..+1.62 m, grip origin Y=0, CastShadow=Off, 3 surfaces).
        // Uses 100% native AppendFrom primitives (zero mixed raw AddVertex!) so the broad gleaming steel spearhead ALWAYS renders cleanly!
        private static Node3D CreateSubstantialShowcasePolearm()
        {
            var root = new Node3D { Name = "SculptedOakSteelPolearm" };
            var oakMat = new StandardMaterial3D { AlbedoColor = new Color(0.56f, 0.37f, 0.20f), Roughness = 0.66f, Metallic = 0.04f };
            var brassMat = new StandardMaterial3D { AlbedoColor = new Color(0.88f, 0.72f, 0.30f), Roughness = 0.26f, Metallic = 0.80f };
            var steelMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.98f, 0.99f, 1.00f), Roughness = 0.20f, Metallic = 0.78f,
                EmissionEnabled = true, Emission = new Color(0.85f, 0.90f, 0.98f), EmissionEnergyMultiplier = 0.32f
            };
            var stWood = new SurfaceTool(); stWood.Begin(Mesh.PrimitiveType.Triangles);
            stWood.AppendFrom(new CylinderMesh { TopRadius = 0.033f, BottomRadius = 0.035f, Height = 1.60f, RadialSegments = 10 }, 0, new Transform3D(Basis.Identity, new Vector3(0f, 0.36f, 0f)));
            root.AddChild(new MeshInstance3D { Name = "PolearmOakShaft", Mesh = stWood.Commit(), MaterialOverride = oakMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On });

            var stBrass = new SurfaceTool(); stBrass.Begin(Mesh.PrimitiveType.Triangles);
            stBrass.AppendFrom(new CylinderMesh { TopRadius = 0.046f, BottomRadius = 0.042f, Height = 0.11f, RadialSegments = 10 }, 0, new Transform3D(Basis.Identity, new Vector3(0f, 1.16f, 0f)));
            stBrass.AppendFrom(new CylinderMesh { TopRadius = 0.038f, BottomRadius = 0.038f, Height = 0.07f, RadialSegments = 8 }, 0, new Transform3D(Basis.Identity, new Vector3(0f, -0.44f, 0f)));
            root.AddChild(new MeshInstance3D { Name = "PolearmBrassFittings", Mesh = stBrass.Commit(), MaterialOverride = brassMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On });

            // Broad gleaming brushed-steel diamond leaf spearhead (Y=1.18..1.62 m, 13.6 cm wide along local Z facing camera!) + steel cross-lug.
            var stSteel = new SurfaceTool(); stSteel.Begin(Mesh.PrimitiveType.Triangles);
            var flatDiamond = Basis.FromScale(new Vector3(0.34f, 1.0f, 1.0f));
            stSteel.AppendFrom(new BoxMesh { Size = new Vector3(0.038f, 0.032f, 0.175f) }, 0, new Transform3D(Basis.Identity, new Vector3(0f, 1.19f, 0f)));
            stSteel.AppendFrom(new CylinderMesh { TopRadius = 0.068f, BottomRadius = 0.036f, Height = 0.10f, RadialSegments = 4 }, 0, new Transform3D(flatDiamond, new Vector3(0f, 1.24f, 0f)));
            stSteel.AppendFrom(new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.068f, Height = 0.34f, RadialSegments = 4 }, 0, new Transform3D(flatDiamond, new Vector3(0f, 1.46f, 0f)));
            root.AddChild(new MeshInstance3D { Name = "PolearmSteelHead", Mesh = stSteel.Commit(), MaterialOverride = steelMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.On });
            return root;
        }

        private void CullShowcaseIntrudingVehicles(Vector3 anchor, float minDistM)
        {
            if (_host == null) return;
            if (_cachedVehiclesNode == null || !GodotObject.IsInstanceValid(_cachedVehiclesNode))
                _cachedVehiclesNode = FindNodeByName(_host, "RealVehicles") ?? FindNodeByName(_host, "SimVehicles");
            if (_cachedVehiclesNode == null) return;
            var minSq = minDistM * minDistM;
            if (_cachedVehiclesNode is MultiMeshInstance3D singleMmi) { CullVehicleMultiMesh(singleMmi, anchor, minSq); return; }
            for (var i = 0; i < _cachedVehiclesNode.GetChildCount(); i++)
                if (_cachedVehiclesNode.GetChild(i) is MultiMeshInstance3D mmi) CullVehicleMultiMesh(mmi, anchor, minSq);
        }

        private static void CullVehicleMultiMesh(MultiMeshInstance3D mmi, Vector3 anchor, float minSq)
        {
            var mm = mmi?.Multimesh;
            if (mm == null || mm.VisibleInstanceCount <= 0) return;
            for (var i = 0; i < mm.VisibleInstanceCount; i++)
            {
                var xf = mm.GetInstanceTransform(i);
                var dx = xf.Origin.X - anchor.X; var dz = xf.Origin.Z - anchor.Z;
                if (dx * dx + dz * dz < minSq) mm.SetInstanceTransform(i, new Transform3D(Basis.FromScale(Vector3.Zero), xf.Origin));
            }
        }

        private static Node FindNodeByName(Node root, string targetName)
        {
            if (root == null) return null;
            if (root.Name.ToString().Equals(targetName, StringComparison.Ordinal)) return root;
            for (var i = 0; i < root.GetChildCount(); i++)
            {
                var found = FindNodeByName(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
