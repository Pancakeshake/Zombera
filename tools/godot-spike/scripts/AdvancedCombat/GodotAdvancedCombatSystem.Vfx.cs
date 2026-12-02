// GodotAdvancedCombatSystem.Vfx.cs — Milestone G49 / Lane A8 upgraded 3D VFX:
// visible arrow/bolt flight streaks, RPG/grenade fiery flash + TorusMesh shockwave rings + debris sparks,
// grounded multi-part 3D bear-trap/spiked-board/tripwire-mine/barbed-wire meshes at Y=0,
// shield block/parry metallic spark bursts, and persistent metallic ground brass shell-casing piles.
// Strict compliance: CastShadow = Off, ALL lights ShadowEnabled = false, .SrgbToLinear() inline on every SetInstanceColor.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotAdvancedCombatSystem
    {
        public const int MaxCombatSparks = 96;
        private const int MaxTrapSubParts = MaxTraps * 5;
        private const int MaxBowArcDots = MaxBowArcSamples + 2;
        private const float BlastFlashDurationSec = 0.28f;

        private struct CombatSparkParticle
        {
            public bool Active;
            public Vector3 Pos, Vel;
            public float AgeSec, MaxAgeSec, Scale;
            public Color Color;
        }

        private static readonly Color ColArrowStreak = new(1.00f, 0.92f, 0.68f, 0.72f);
        private static readonly Color ColBoltStreak = new(0.72f, 0.90f, 1.00f, 0.78f);
        private static readonly Color ColShockwave = new(1.00f, 0.64f, 0.22f, 0.85f);
        private static readonly Color ColFireballCore = new(1.00f, 0.86f, 0.38f, 0.92f);
        private static readonly Color ColBlastDebris = new(0.98f, 0.44f, 0.10f, 0.95f);
        private static readonly Color ColParrySpark = new(1.00f, 0.95f, 0.62f, 1.00f);
        private static readonly Color ColBlockSpark = new(0.86f, 0.74f, 0.44f, 0.95f);
        private static readonly Color ColTrapSteel = new(0.28f, 0.30f, 0.34f);
        private static readonly Color ColTrapJaw = new(0.48f, 0.50f, 0.54f);
        private static readonly Color ColBarbedWire = new(0.36f, 0.38f, 0.40f);
        private static readonly Color ColArmedLed = new(0.96f, 0.16f, 0.14f);
        private static readonly Color ColArmingLed = new(0.96f, 0.72f, 0.18f);
        private static readonly Color ColArcLow = new(0.94f, 0.66f, 0.24f, 0.68f);
        private static readonly Color ColArcSweet = new(0.24f, 0.94f, 0.64f, 0.92f);

        private readonly CombatSparkParticle[] _sparks = new CombatSparkParticle[MaxCombatSparks];
        private MultiMesh _arrowStreakMm, _bowArcMm, _shockwaveMm, _fireballMm, _sparkMm;
        private OmniLight3D _blastLight;
        private float _blastFlashTimer;
        private int _sparkCursor;

        public int ActiveSparkCount { get; private set; }

        private void InitializeVfxPools()
        {
            _arrowMm = CreatePool("AdvCombatArrows", MaxArrows, new BoxMesh { Size = Vector3.One }, 0.45f, 0.35f, false);
            _arrowStreakMm = CreatePool("AdvCombatArrowStreaks", MaxArrows, new BoxMesh { Size = Vector3.One }, 1.0f, 0f, true);
            _bowArcMm = CreatePool("AdvCombatBowDrawArc", MaxBowArcDots, new SphereMesh { Radius = 0.065f, Height = 0.13f, RadialSegments = 8, Rings = 4 }, 1.0f, 0f, true);
            _explosiveMm = CreatePool("AdvCombatExplosives", MaxExplosives, new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.08f, Height = 0.46f, RadialSegments = 8 }, 0.48f, 0.42f, false);
            _shockwaveMm = CreatePool("AdvCombatShockwaves", MaxBlastRings, new TorusMesh { InnerRadius = 0.82f, OuterRadius = 1.0f, Rings = 16, RingSegments = 8 }, 1.0f, 0f, true);
            _fireballMm = CreatePool("AdvCombatFireballs", MaxBlastRings, new SphereMesh { Radius = 0.5f, Height = 1.0f, RadialSegments = 10, Rings = 6 }, 1.0f, 0f, true);
            _sparkMm = CreatePool("AdvCombatSparks", MaxCombatSparks, new BoxMesh { Size = new Vector3(0.03f, 0.03f, 0.22f) }, 1.0f, 0f, true);
            _trapMm = CreatePool("AdvCombatTraps", MaxTrapSubParts, new BoxMesh { Size = Vector3.One }, 0.58f, 0.45f, false);
            _casingMm = CreatePool("AdvCombatShellCasings", MaxShellCasings, new CylinderMesh { TopRadius = 0.009f, BottomRadius = 0.009f, Height = 0.038f, RadialSegments = 6, Rings = 1 }, 0.28f, 0.78f, false);

            _blastLight = new OmniLight3D
            {
                Name = "AdvCombatBlastLight", Visible = false, LightEnergy = 0f,
                LightColor = new Color(1.0f, 0.56f, 0.18f), OmniRange = 16f, OmniAttenuation = 1.4f,
                ShadowEnabled = false, LightVolumetricFogEnergy = 0f
            };
            _root.AddChild(_blastLight);
        }

        private void TriggerBlastFlashAndSparks(Vector3 blastPos, float blastRadiusM)
        {
            _blastFlashTimer = BlastFlashDurationSec;
            if (_blastLight != null)
            {
                _blastLight.GlobalPosition = blastPos + new Vector3(0f, 1.1f, 0f);
                _blastLight.OmniRange = Math.Clamp(blastRadiusM * 2.2f, 10f, 22f);
                _blastLight.LightEnergy = 5.5f;
                _blastLight.Visible = true;
            }
            for (var i = 0; i < 18; i++)
            {
                var ang = i * (MathF.Tau / 18f) + (_sparkCursor * 0.37f);
                var spd = 6.0f + (i % 5) * 2.4f;
                var up = 4.2f + (i % 4) * 1.9f;
                var col = (i % 3 == 0) ? ColFireballCore : ColBlastDebris;
                EmitSpark(blastPos + new Vector3(0f, 0.35f, 0f), new Vector3(MathF.Cos(ang) * spd, up, MathF.Sin(ang) * spd), 0.42f + (i % 3) * 0.10f, 1.15f, col);
            }
        }

        private void SpawnShieldSparks(Vector3 worldPos, bool isParry)
        {
            var burstCount = isParry ? 14 : 8;
            var origin = worldPos + new Vector3(0f, 1.25f, 0f);
            for (var i = 0; i < burstCount; i++)
            {
                var ang = i * (MathF.Tau / burstCount) + (_sparkCursor * 0.21f);
                var spd = (isParry ? 4.8f : 3.2f) + (i % 4) * 1.1f;
                var up = 1.5f + (i % 3) * 1.2f;
                var col = isParry ? ColParrySpark : ColBlockSpark;
                EmitSpark(origin, new Vector3(MathF.Cos(ang) * spd, up, MathF.Sin(ang) * spd), isParry ? 0.32f : 0.22f, isParry ? 1.1f : 0.78f, col);
            }
            if (isParry)
            {
                _blasts[_blastCursor] = new BlastRingRecord { Active = true, Pos = worldPos + new Vector3(0f, 0.85f, 0f), AgeSec = 0.18f, MaxRadiusM = 2.6f };
                _blastCursor = (_blastCursor + 1) % MaxBlastRings;
            }
        }

        private void SpawnTrapArmSparks(Vector3 trapPos)
        {
            var origin = trapPos + new Vector3(0f, 0.14f, 0f);
            for (var i = 0; i < 6; i++)
            {
                var ang = i * (MathF.Tau / 6f);
                EmitSpark(origin, new Vector3(MathF.Cos(ang) * 1.4f, 1.6f, MathF.Sin(ang) * 1.4f), 0.24f, 0.65f, ColArmingLed);
            }
        }

        private void SpawnTrapTriggerSparks(Vector3 trapPos, DeployedTrapKind kind)
        {
            var origin = trapPos + new Vector3(0f, 0.20f, 0f);
            var count = kind == DeployedTrapKind.TinCanAlarm ? 10 : 12;
            var col = kind == DeployedTrapKind.TinCanAlarm ? ColArmingLed : ColParrySpark;
            for (var i = 0; i < count; i++)
            {
                var ang = i * (MathF.Tau / count) + (_sparkCursor * 0.29f);
                var spd = 2.6f + (i % 4) * 0.9f;
                EmitSpark(origin, new Vector3(MathF.Cos(ang) * spd, 2.2f + (i % 3) * 0.8f, MathF.Sin(ang) * spd), 0.30f, 0.90f, col);
            }
        }

        private void EmitSpark(Vector3 pos, Vector3 vel, float maxAgeSec, float scale, Color color)
        {
            _sparks[_sparkCursor] = new CombatSparkParticle { Active = true, Pos = pos, Vel = vel, AgeSec = 0f, MaxAgeSec = maxAgeSec, Scale = scale, Color = color };
            _sparkCursor = (_sparkCursor + 1) % MaxCombatSparks;
        }

        private void StepVfxParticles(float dt)
        {
            if (_blastFlashTimer > 0f)
            {
                _blastFlashTimer = MathF.Max(0f, _blastFlashTimer - dt);
                if (_blastLight != null)
                {
                    var f = _blastFlashTimer / BlastFlashDurationSec;
                    _blastLight.LightEnergy = 5.5f * f * f;
                    _blastLight.Visible = _blastFlashTimer > 0.001f;
                }
            }

            var active = 0;
            for (var i = 0; i < MaxCombatSparks; i++)
            {
                ref var s = ref _sparks[i];
                if (!s.Active) continue;
                s.AgeSec += dt;
                if (s.AgeSec >= s.MaxAgeSec) { s.Active = false; continue; }
                s.Vel.Y -= 12.0f * dt;
                s.Pos += s.Vel * dt;
                var gy = SampleGroundY(s.Pos.X, s.Pos.Z) + 0.03f;
                if (s.Pos.Y < gy) { s.Pos.Y = gy; s.Vel.Y = MathF.Abs(s.Vel.Y) * 0.32f; s.Vel.X *= 0.65f; s.Vel.Z *= 0.65f; }
                active++;
            }
            ActiveSparkCount = active;
        }

        private void FlushMultiMeshes()
        {
            if (_arrowMm == null) return;
            FlushArrowsAndStreaks();
            FlushBowDrawArc();
            FlushExplosivesAndBlasts();
            FlushSparks();
            FlushGroundedTraps();
            FlushShellCasings();
        }

        private void FlushBowDrawArc()
        {
            if (_bowArcMm == null) return;
            if (!_bowDraw.IsDrawing || _bowDraw.ArcSampleCount <= 0)
            {
                _bowArcMm.VisibleInstanceCount = 0;
                return;
            }

            var tensionT = Math.Clamp((_bowDraw.Tension01 - BowDrawState.MinTension) / (1f - BowDrawState.MinTension), 0f, 1f);
            var col = _bowDraw.IsSweetSpot ? ColArcSweet : ColArcLow.Lerp(ColParrySpark, tensionT);
            var count = Math.Min(_bowDraw.ArcSampleCount, MaxBowArcSamples);
            var idx = 0;
            for (var i = 0; i < count; i++)
            {
                var isLanding = i == count - 1;
                var sc = isLanding ? new Vector3(2.4f, 0.35f, 2.4f) : Vector3.One * (0.75f + 0.45f * tensionT);
                var fade = isLanding ? 1.0f : Math.Clamp(1f - i / (float)(count + 2), 0.35f, 1f);
                var dotCol = new Color(col.R, col.G, col.B, col.A * fade);
                _bowArcMm.SetInstanceTransform(idx, new Transform3D(Basis.FromScale(sc), _bowArcPoints[i]));
                _bowArcMm.SetInstanceColor(idx++, dotCol.SrgbToLinear());
            }
            _bowArcMm.VisibleInstanceCount = idx;
        }

        private void FlushArrowsAndStreaks()
        {
            int ac = 0, sc = 0;
            for (var i = 0; i < MaxArrows; i++)
            {
                if (!_arrows[i].Active) continue;
                var dir = _arrows[i].Dir.LengthSquared() > 1e-4f ? _arrows[i].Dir.Normalized() : Vector3.Forward;
                var look = Basis.LookingAt(dir, Vector3.Up);
                var shaftLen = _arrows[i].IsCrossbow ? 0.54f : 0.80f;
                _arrowMm.SetInstanceTransform(ac, new Transform3D(look * Basis.FromScale(new Vector3(0.026f, 0.026f, shaftLen)), _arrows[i].Pos));
                _arrowMm.SetInstanceColor(ac++, (_arrows[i].IsCrossbow ? ColBoltSteel : ColArrowWood).SrgbToLinear());

                if (!_arrows[i].Stuck && _arrowStreakMm != null)
                {
                    var trailLen = Math.Clamp(_arrows[i].Vel.Length() * 0.045f, 0.45f, 2.4f);
                    var trailPos = _arrows[i].Pos - dir * (trailLen * 0.5f + shaftLen * 0.3f);
                    _arrowStreakMm.SetInstanceTransform(sc, new Transform3D(look * Basis.FromScale(new Vector3(0.022f, 0.022f, trailLen)), trailPos));
                    _arrowStreakMm.SetInstanceColor(sc++, (_arrows[i].IsCrossbow ? ColBoltStreak : ColArrowStreak).SrgbToLinear());
                }
            }
            _arrowMm.VisibleInstanceCount = ac;
            if (_arrowStreakMm != null) _arrowStreakMm.VisibleInstanceCount = sc;
        }

        private void FlushExplosivesAndBlasts()
        {
            int ec = 0, rc = 0, fc = 0;
            for (var i = 0; i < MaxExplosives; i++)
            {
                if (!_explosives[i].Active) continue;
                var vel = _explosives[i].Vel;
                var rot = vel.LengthSquared() > 0.25f ? Basis.LookingAt(vel.Normalized(), Vector3.Up) : Basis.Identity;
                var sc = _explosives[i].IsRpg ? new Vector3(0.11f, 0.11f, 0.62f) : new Vector3(0.13f, 0.17f, 0.13f);
                _explosiveMm.SetInstanceTransform(ec, new Transform3D(rot * Basis.FromScale(sc), _explosives[i].Pos));
                _explosiveMm.SetInstanceColor(ec++, (_explosives[i].IsRpg ? ColRocket : ColGrenade).SrgbToLinear());
            }
            for (var i = 0; i < MaxBlastRings; i++)
            {
                if (!_blasts[i].Active) continue;
                var t = Math.Clamp(_blasts[i].AgeSec / 0.55f, 0f, 1f);
                var ringR = MathF.Max(0.45f, _blasts[i].MaxRadiusM * (0.18f + 0.82f * MathF.Sqrt(t)));
                var ringCol = new Color(ColShockwave.R, ColShockwave.G, ColShockwave.B, (1f - t) * 0.85f);
                _shockwaveMm.SetInstanceTransform(rc, new Transform3D(Basis.FromScale(new Vector3(ringR, 0.45f + (1f - t) * 0.4f, ringR)), _blasts[i].Pos + new Vector3(0f, 0.18f, 0f)));
                _shockwaveMm.SetInstanceColor(rc++, ringCol.SrgbToLinear());

                if (t < 0.65f)
                {
                    var ft = t / 0.65f;
                    var coreR = _blasts[i].MaxRadiusM * (0.22f + 0.48f * ft);
                    var coreCol = ColFireballCore.Lerp(ColBlastFire, ft);
                    coreCol.A = (1f - ft) * 0.90f;
                    _fireballMm.SetInstanceTransform(fc, new Transform3D(Basis.FromScale(new Vector3(coreR, coreR * 0.85f, coreR)), _blasts[i].Pos + new Vector3(0f, coreR * 0.35f, 0f)));
                    _fireballMm.SetInstanceColor(fc++, coreCol.SrgbToLinear());
                }
            }
            _explosiveMm.VisibleInstanceCount = ec;
            _shockwaveMm.VisibleInstanceCount = rc;
            _fireballMm.VisibleInstanceCount = fc;
        }

        private void FlushSparks()
        {
            if (_sparkMm == null) return;
            var sc = 0;
            for (var i = 0; i < MaxCombatSparks; i++)
            {
                if (!_sparks[i].Active) continue;
                var fade = 1f - Math.Clamp(_sparks[i].AgeSec / MathF.Max(0.05f, _sparks[i].MaxAgeSec), 0f, 1f);
                var dir = _sparks[i].Vel.LengthSquared() > 0.04f ? _sparks[i].Vel.Normalized() : Vector3.Up;
                var look = Basis.LookingAt(dir, MathF.Abs(dir.Y) > 0.92f ? Vector3.Right : Vector3.Up);
                var c = new Color(_sparks[i].Color.R * fade, _sparks[i].Color.G * fade, _sparks[i].Color.B * fade, fade);
                _sparkMm.SetInstanceTransform(sc, new Transform3D(look * Basis.FromScale(Vector3.One * _sparks[i].Scale), _sparks[i].Pos));
                _sparkMm.SetInstanceColor(sc++, c.SrgbToLinear());
            }
            _sparkMm.VisibleInstanceCount = sc;
        }

        private void FlushGroundedTraps()
        {
            var tc = 0;
            for (var i = 0; i < MaxTraps && tc + 5 <= MaxTrapSubParts; i++)
            {
                if (!_traps[i].Active) continue;
                var t = _traps[i];
                var basePos = new Vector3(t.Pos.X, SampleGroundY(t.Pos.X, t.Pos.Z), t.Pos.Z);
                var statusCol = t.Armed ? ColArmedLed : ColArmingLed;
                if (t.Kind == DeployedTrapKind.BearTrap)
                {
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.025f, 0f), new Vector3(0.46f, 0.05f, 0.46f), 0f, ColTrapSteel);
                    var jawSpread = t.Triggered ? 0.05f : 0.16f;
                    EmitTrapPart(ref tc, basePos + new Vector3(-jawSpread, 0.08f, 0f), new Vector3(0.06f, 0.11f, 0.42f), 0.18f, ColTrapJaw);
                    EmitTrapPart(ref tc, basePos + new Vector3(jawSpread, 0.08f, 0f), new Vector3(0.06f, 0.11f, 0.42f), -0.18f, ColTrapJaw);
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.07f, 0f), new Vector3(0.07f, 0.03f, 0.07f), 0f, statusCol);
                }
                else if (t.Kind == DeployedTrapKind.SpikedBoard)
                {
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.03f, 0f), new Vector3(1.10f, 0.06f, 0.44f), 0f, ColSpikeBoard);
                    EmitTrapPart(ref tc, basePos + new Vector3(-0.34f, 0.13f, 0f), new Vector3(0.04f, 0.18f, 0.04f), 0.15f, ColTrapJaw);
                    EmitTrapPart(ref tc, basePos + new Vector3(0.00f, 0.14f, 0f), new Vector3(0.04f, 0.20f, 0.04f), -0.10f, ColTrapJaw);
                    EmitTrapPart(ref tc, basePos + new Vector3(0.34f, 0.13f, 0f), new Vector3(0.04f, 0.18f, 0.04f), 0.12f, ColTrapJaw);
                    EmitTrapPart(ref tc, basePos + new Vector3(0.48f, 0.07f, 0f), new Vector3(0.06f, 0.03f, 0.06f), 0f, statusCol);
                }
                else if (t.Kind == DeployedTrapKind.TripwireMine)
                {
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.07f, 0f), new Vector3(0.30f, 0.14f, 0.30f), 0f, ColMine);
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.15f, 0f), new Vector3(0.06f, 0.04f, 0.06f), 0f, statusCol);
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.22f, 0f), new Vector3(1.65f, 0.025f, 0.025f), 0f, ColBarbedWire);
                }
                else
                {
                    EmitTrapPart(ref tc, basePos + new Vector3(-0.65f, 0.24f, 0f), new Vector3(0.05f, 0.48f, 0.05f), 0f, ColSpikeBoard);
                    EmitTrapPart(ref tc, basePos + new Vector3(0.65f, 0.24f, 0f), new Vector3(0.05f, 0.48f, 0.05f), 0f, ColSpikeBoard);
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.34f, 0f), new Vector3(1.30f, 0.02f, 0.02f), 0f, ColBarbedWire);
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.26f, 0f), new Vector3(0.14f, 0.16f, 0.14f), 0f, ColTinCan);
                    EmitTrapPart(ref tc, basePos + new Vector3(0f, 0.38f, 0f), new Vector3(0.06f, 0.04f, 0.06f), 0f, statusCol);
                }
            }
            _trapMm.VisibleInstanceCount = tc;
        }

        private void EmitTrapPart(ref int idx, Vector3 pos, Vector3 scale, float rollRad, Color col)
        {
            if (idx >= MaxTrapSubParts) return;
            var basis = Basis.FromEuler(new Vector3(0f, 0f, rollRad)) * Basis.FromScale(scale);
            _trapMm.SetInstanceTransform(idx, new Transform3D(basis, pos));
            _trapMm.SetInstanceColor(idx++, col.SrgbToLinear());
        }

        private void FlushShellCasings()
        {
            var cc = 0;
            for (var i = 0; i < MaxShellCasings; i++)
            {
                if (!_casings[i].Active) continue;
                var isShot = _casings[i].Caliber == ShellCasingCaliber.Shotgun12ga;
                var sc = isShot ? new Vector3(1.35f, 1.55f, 1.35f) : Vector3.One;
                var rot = Basis.FromEuler(new Vector3(MathF.PI * 0.5f, _casings[i].YawRad, 0f)) * Basis.FromScale(sc);
                _casingMm.SetInstanceTransform(cc, new Transform3D(rot, _casings[i].Pos));
                _casingMm.SetInstanceColor(cc++, (isShot ? ColShotgunHull : ColBrass).SrgbToLinear());
            }
            _casingMm.VisibleInstanceCount = cc;
        }

        private MultiMesh CreatePool(string name, int cap, Mesh mesh, float rough, float metallic, bool additiveUnshaded)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = mesh };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = rough, Metallic = metallic };
            if (additiveUnshaded)
            {
                mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                mat.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
                mat.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled;
                mat.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = mat });
            return mm;
        }
    }
}
