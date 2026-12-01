// GodotAdvancedCombatSystem.cs — Milestone G49 bows/crossbows (silent + mounted horse bonus),
// grenades & RPG explosives (wired to G24 Destruction, G33 Fire, G32 Gore), deployed base traps,
// timed shield block/parry stagger, and 256-cap persistent spent shell casing piles.
// Zero-GC pooled MultiMeshInstance3D visuals (CastShadow = Off, .SrgbToLinear() on all colors).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotAdvancedCombatSystem
    {
        public const int MaxArrows = 96;
        public const int MaxExplosives = 24;
        public const int MaxBlastRings = 16;
        public const int MaxTraps = 48;
        public const int MaxShellCasings = 256;

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColArrowWood = new(0.66f, 0.48f, 0.26f);
        private static readonly Color ColBoltSteel = new(0.76f, 0.80f, 0.86f);
        private static readonly Color ColRocket = new(0.32f, 0.38f, 0.28f);
        private static readonly Color ColGrenade = new(0.24f, 0.32f, 0.22f);
        private static readonly Color ColBlastFire = new(1.00f, 0.48f, 0.12f);
        private static readonly Color ColBearTrap = new(0.34f, 0.36f, 0.40f);
        private static readonly Color ColSpikeBoard = new(0.56f, 0.40f, 0.24f);
        private static readonly Color ColMine = new(0.72f, 0.18f, 0.16f);
        private static readonly Color ColTinCan = new(0.78f, 0.80f, 0.84f);
        private static readonly Color ColBrass = new(0.88f, 0.72f, 0.28f);
        private static readonly Color ColShotgunHull = new(0.78f, 0.16f, 0.16f);

        private readonly ArrowProjectileRecord[] _arrows = new ArrowProjectileRecord[MaxArrows];
        private readonly ExplosiveProjectileRecord[] _explosives = new ExplosiveProjectileRecord[MaxExplosives];
        private readonly BlastRingRecord[] _blasts = new BlastRingRecord[MaxBlastRings];
        private readonly DeployedTrapRecord[] _traps = new DeployedTrapRecord[MaxTraps];
        private readonly ShellCasingRecord[] _casings = new ShellCasingRecord[MaxShellCasings];

        private ZomberaMain _host;
        private Node3D _root;
        private MultiMesh _arrowMm, _explosiveMm, _trapMm, _casingMm;
        private ShieldParryState _shield;
        private int _arrowCursor, _explosiveCursor, _blastCursor, _trapCursor, _casingCursor, _nextTrapId = 1;
        private bool _hasBoughtCrossbowGlb, _hasBoughtRpgGlb;

        public ShieldParryState ShieldState => _shield;
        public bool HasBoughtCrossbowGlb => _hasBoughtCrossbowGlb;
        public bool HasBoughtRpgGlb => _hasBoughtRpgGlb;
        public int ActiveCasingCount { get; private set; }
        public int ActiveTrapCount { get; private set; }
        public int ActiveArrowCount { get; private set; }

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            _shield.Reset();
            if (host?.BoughtAssets != null)
            {
                _hasBoughtCrossbowGlb = host.BoughtAssets.TryGetEntry("weapons", "crossbow", out _);
                _hasBoughtRpgGlb = host.BoughtAssets.TryGetEntry("weapons", "rocket_propelled_rifl", out _);
            }
            if (host == null || _root != null) return;

            _root = new Node3D { Name = "AdvancedCombatVisuals" };
            host.AddChild(_root);
            _arrowMm = CreatePool("AdvCombatArrows", MaxArrows, 0.55f);
            _explosiveMm = CreatePool("AdvCombatExplosives", MaxExplosives + MaxBlastRings, 0.45f);
            _trapMm = CreatePool("AdvCombatTraps", MaxTraps, 0.65f);
            _casingMm = CreatePool("AdvCombatShellCasings", MaxShellCasings, 0.30f);
            InitializeBoughtWeapons(host);
        }

        public void Tick(float dt)
        {
            var step = Math.Clamp(dt, 0f, 0.1f);
            StepArrows(step);
            StepExplosives(step);
            StepBlastRings(step);
            StepTraps(step);
            StepShield(step);
            FlushMultiMeshes();
        }

        public ArrowProjectileRecord DrawAndFireBow(
            Vector3 origin, Vector3 dir, float drawTension, bool isMounted, bool isCrossbow, ArcheryWeaponKind? kindOverride = null)
        {
            var kind = kindOverride ?? (isCrossbow ? ArcheryWeaponKind.Crossbow : ArcheryWeaponKind.CompoundBow);
            var spec = ArcheryWeaponSpec.For(kind);
            var tension = isCrossbow ? 1f : Math.Clamp(drawTension, 0.35f, 1f);
            var mounted = isMounted || _host?.HorseRiding?.IsMounted == true;
            var normDir = dir.LengthSquared() > 1e-4f ? dir.Normalized() : Vector3.Forward;

            var rec = new ArrowProjectileRecord
            {
                Active = true, Stuck = false, Recoverable = true,
                IsCrossbow = kind == ArcheryWeaponKind.Crossbow,
                IsMountedShot = mounted,
                Pos = origin,
                Dir = normDir,
                Vel = normDir * (spec.BaseSpeedMps * tension * (mounted ? 1.12f : 1f)),
                Damage = spec.BaseDamage * tension * (mounted ? spec.MountedDamageMult : 1f),
                NoiseRadiusM = spec.NoiseRadiusM,
                GravityScale = spec.GravityScale,
                AgeSec = 0f
            };
            _arrows[_arrowCursor] = rec;
            _arrowCursor = (_arrowCursor + 1) % MaxArrows;
            ShowActiveWeaponAt("crossbow", origin, normDir);
            PlayCue("ui_click", origin);
            return rec;
        }

        public int RecoverNearbyArrows(Vector3 pos, float radiusM = 2.5f)
        {
            var r2 = radiusM * radiusM;
            var recovered = 0;
            for (var i = 0; i < MaxArrows; i++)
            {
                if (!_arrows[i].Active || !_arrows[i].Stuck || !_arrows[i].Recoverable) continue;
                if (_arrows[i].Pos.DistanceSquaredTo(pos) > r2) continue;
                _arrows[i].Active = false;
                recovered++;
            }
            return recovered;
        }

        public ExplosiveProjectileRecord LaunchExplosive(Vector3 origin, Vector3 dir, bool isRpg)
        {
            var normDir = dir.LengthSquared() > 1e-4f ? dir.Normalized() : Vector3.Forward;
            var rec = new ExplosiveProjectileRecord
            {
                Active = true, IsRpg = isRpg, Pos = origin,
                Vel = isRpg ? normDir * 36f : (normDir * 15f + Vector3.Up * 6.5f),
                FuseRemainingSec = isRpg ? 4.5f : 2.6f,
                BlastRadiusM = isRpg ? 8.0f : 6.5f,
                BlastDamage = isRpg ? 260f : 175f,
                Bounces = 0
            };
            _explosives[_explosiveCursor] = rec;
            _explosiveCursor = (_explosiveCursor + 1) % MaxExplosives;
            if (isRpg) ShowActiveWeaponAt("rocket_propelled_rifl", origin, normDir);
            PlayCue(isRpg ? "gunshot" : "ui_click", origin);
            return rec;
        }

        public ExplosiveDetonationResult DetonateExplosive(
            Vector3 blastPos, float blastRadiusM, float blastDamage, int explicitGoreActorId = -1)
        {
            var hitBldg = _host?.DestructibleBuildings?.DamageBuildingAtPoint(blastPos, blastDamage * 1.4f, BuildingDamageSource.Explosive) != null;
            var ignited = _host?.FireSystem?.IgniteCell(blastPos, 0.90f) != null;

            var goreTriggered = false;
            var gore = _host?.GoreSystem;
            if (gore != null)
            {
                if (explicitGoreActorId >= 0)
                {
                    var gr = gore.ApplyHitGore(explicitGoreActorId, blastPos, Vector3.Up, blastDamage, GoreZone.LeftArm, heavyOrExplosive: true, lethal: true);
                    goreTriggered = gr.TriggeredRagdoll || gr.SeveredNow != GoreZone.None;
                }
                var zombies = _host?.LastFrame?.Zombies;
                if (zombies != null)
                {
                    var r2 = blastRadiusM * blastRadiusM;
                    for (var i = 0; i < zombies.Count; i++)
                    {
                        var z = zombies[i];
                        var dx = z.X - blastPos.X; var dz = z.Z - blastPos.Z;
                        if (dx * dx + dz * dz > r2) continue;
                        var zPos = new Vector3(z.X, SampleGroundY(z.X, z.Z) + 1.0f, z.Z);
                        var gr = gore.ApplyHitGore(z.Id, zPos, (zPos - blastPos).Normalized(), blastDamage, GoreZone.LeftArm, heavyOrExplosive: true, lethal: true);
                        if (gr.TriggeredRagdoll || gr.SeveredNow != GoreZone.None) goreTriggered = true;
                    }
                }
            }

            _blasts[_blastCursor] = new BlastRingRecord { Active = true, Pos = blastPos, AgeSec = 0f, MaxRadiusM = blastRadiusM };
            _blastCursor = (_blastCursor + 1) % MaxBlastRings;
            _host?.OutbreakHeatmap?.TriggerNoiseEvent(blastPos.X, blastPos.Z, 122f, "Explosive Blast", stepImmediately: false);
            _host?.Subsystems?.WorldBuilder?.TriggerVfxEvent("explosion", blastPos, Math.Clamp(blastRadiusM / 6f, 0.8f, 2f));
            PlayCue("gunshot", blastPos);
            return new ExplosiveDetonationResult(blastPos, blastRadiusM, hitBldg, ignited, goreTriggered);
        }

        public DeployedTrapRecord DeployTrap(Vector3 pos, DeployedTrapKind kind)
        {
            var gy = SampleGroundY(pos.X, pos.Z);
            var rec = new DeployedTrapRecord
            {
                Id = _nextTrapId++, Active = true, Armed = false, Triggered = false, Kind = kind,
                Pos = new Vector3(pos.X, gy + 0.04f, pos.Z),
                ArmTimerSec = 0.6f,
                TriggerRadiusM = kind == DeployedTrapKind.TinCanAlarm ? 2.2f : 1.45f,
                Damage = kind switch { DeployedTrapKind.BearTrap => 48f, DeployedTrapKind.SpikedBoard => 26f, DeployedTrapKind.TripwireMine => 145f, _ => 0f },
                ImmobilizeSec = kind switch { DeployedTrapKind.BearTrap => 4.5f, DeployedTrapKind.SpikedBoard => 1.8f, _ => 0f },
                AlertRadiusM = kind == DeployedTrapKind.TinCanAlarm ? 45f : (kind == DeployedTrapKind.TripwireMine ? 75f : 8f),
                ImmobilizedActorId = -1
            };
            _traps[_trapCursor] = rec;
            _trapCursor = (_trapCursor + 1) % MaxTraps;
            PlayCue("build_place", rec.Pos);
            return rec;
        }

        public TrapTriggerResult TriggerTrapCheck(int actorId, Vector3 pos, bool forceArmed = false)
        {
            for (var i = 0; i < MaxTraps; i++)
            {
                ref var t = ref _traps[i];
                if (!t.Active || t.Triggered || (!t.Armed && !forceArmed)) continue;
                var dx = t.Pos.X - pos.X; var dz = t.Pos.Z - pos.Z;
                if (dx * dx + dz * dz > t.TriggerRadiusM * t.TriggerRadiusM) continue;

                t.Triggered = true;
                t.ImmobilizedActorId = t.ImmobilizeSec > 0f ? actorId : -1;
                var bleed = t.Kind is DeployedTrapKind.BearTrap or DeployedTrapKind.SpikedBoard;
                var detonate = t.Kind == DeployedTrapKind.TripwireMine;
                if (detonate) DetonateExplosive(t.Pos, 6.0f, t.Damage, actorId);
                else if (t.Kind == DeployedTrapKind.TinCanAlarm)
                {
                    _host?.OutbreakHeatmap?.TriggerNoiseEvent(t.Pos.X, t.Pos.Z, 84f, "TinCan Alarm", stepImmediately: false);
                    PlayCue("wanted_alert", t.Pos);
                }
                else PlayCue("melee_hit", t.Pos);

                if (t.Kind != DeployedTrapKind.SpikedBoard) t.Active = false;
                return new TrapTriggerResult(true, t.Kind, t.Damage, t.ImmobilizeSec, bleed, t.AlertRadiusM, detonate);
            }
            return default;
        }

        public void BeginShieldBlock()
        {
            if (_shield.BlockStamina < 8f) return;
            _shield.ShieldActive = true;
            _shield.BlockElapsedSec = 0f;
            _shield.LastStaggerTriggered = false;
        }

        public void EndShieldBlock() => _shield.ShieldActive = false;

        public float ResolveIncomingMeleeHit(float rawDamage, out bool parried, out bool blocked)
        {
            parried = false; blocked = false;
            _shield.LastStaggerTriggered = false;
            if (!_shield.ShieldActive || rawDamage <= 0f) return MathF.Max(0f, rawDamage);

            if (_shield.BlockElapsedSec <= ShieldParryState.ParryWindowSec && _shield.BlockStamina >= 6f)
            {
                parried = true;
                _shield.BlockStamina = MathF.Max(0f, _shield.BlockStamina - 6f);
                _shield.TotalParries++;
                _shield.LastStaggerTriggered = true;
                PlayCue("build_place", ResolvePlayerPos());
                return 0f;
            }
            if (_shield.BlockStamina >= 10f)
            {
                blocked = true;
                _shield.BlockStamina = MathF.Max(0f, _shield.BlockStamina - 16f);
                _shield.TotalBlocks++;
                PlayCue("melee_hit", ResolvePlayerPos());
                return rawDamage * (1f - ShieldParryState.BlockMitigation);
            }
            _shield.ShieldActive = false;
            return rawDamage;
        }

        public void DropSpentCasing(Vector3 pos, ShellCasingCaliber caliber)
        {
            var gy = SampleGroundY(pos.X, pos.Z);
            var jitterX = ((_casingCursor * 37) % 19 - 9) * 0.035f;
            var jitterZ = ((_casingCursor * 53) % 19 - 9) * 0.035f;
            _casings[_casingCursor] = new ShellCasingRecord
            {
                Active = true,
                Pos = new Vector3(pos.X + jitterX, gy + 0.02f, pos.Z + jitterZ),
                YawRad = (_casingCursor * 1.13f) % Mathf.Tau,
                Caliber = caliber
            };
            _casingCursor = (_casingCursor + 1) % MaxShellCasings;
            if (ActiveCasingCount < MaxShellCasings) ActiveCasingCount++;
        }

        public void Dispose()
        {
            ClearPools();
            if (_root != null && GodotObject.IsInstanceValid(_root)) { _root.GetParent()?.RemoveChild(_root); _root.QueueFree(); }
            _root = null; _arrowMm = null; _explosiveMm = null; _trapMm = null; _casingMm = null;
        }

        private void StepArrows(float dt)
        {
            var active = 0;
            for (var i = 0; i < MaxArrows; i++)
            {
                ref var a = ref _arrows[i];
                if (!a.Active) continue;
                a.AgeSec += dt;
                if (a.AgeSec > 45f) { a.Active = false; continue; }
                active++;
                if (a.Stuck) continue;
                a.Vel.Y -= 9.81f * a.GravityScale * dt;
                a.Pos += a.Vel * dt;
                if (a.Vel.LengthSquared() > 0.25f) a.Dir = a.Vel.Normalized();
                var gy = SampleGroundY(a.Pos.X, a.Pos.Z);
                if (a.Pos.Y <= gy + 0.05f) { a.Pos.Y = gy + 0.05f; a.Vel = Vector3.Zero; a.Stuck = true; }
            }
            ActiveArrowCount = active;
        }

        private void StepExplosives(float dt)
        {
            for (var i = 0; i < MaxExplosives; i++)
            {
                ref var e = ref _explosives[i];
                if (!e.Active) continue;
                e.FuseRemainingSec -= dt;
                if (!e.IsRpg) e.Vel.Y -= 9.81f * dt;
                e.Pos += e.Vel * dt;
                var gy = SampleGroundY(e.Pos.X, e.Pos.Z);
                var hitGround = e.Pos.Y <= gy + 0.12f;
                if (hitGround && !e.IsRpg && e.Bounces < 2)
                {
                    e.Pos.Y = gy + 0.12f; e.Vel.Y = MathF.Abs(e.Vel.Y) * 0.42f; e.Vel.X *= 0.65f; e.Vel.Z *= 0.65f; e.Bounces++;
                }
                if (e.FuseRemainingSec <= 0f || (e.IsRpg && hitGround))
                {
                    e.Active = false;
                    DetonateExplosive(new Vector3(e.Pos.X, MathF.Max(e.Pos.Y, gy + 0.2f), e.Pos.Z), e.BlastRadiusM, e.BlastDamage);
                }
            }
        }

        private void StepBlastRings(float dt)
        {
            for (var i = 0; i < MaxBlastRings; i++)
                if (_blasts[i].Active) { _blasts[i].AgeSec += dt; if (_blasts[i].AgeSec >= 0.55f) _blasts[i].Active = false; }
        }

        private void StepTraps(float dt)
        {
            var active = 0;
            for (var i = 0; i < MaxTraps; i++)
            {
                ref var t = ref _traps[i];
                if (!t.Active) continue;
                active++;
                if (!t.Armed) { t.ArmTimerSec -= dt; if (t.ArmTimerSec <= 0f) t.Armed = true; }
            }
            ActiveTrapCount = active;
            var zombies = _host?.LastFrame?.Zombies;
            if (active == 0 || zombies == null) return;
            for (var z = 0; z < zombies.Count; z++)
                TriggerTrapCheck(zombies[z].Id, new Vector3(zombies[z].X, 0f, zombies[z].Z));
        }

        private void StepShield(float dt)
        {
            if (_shield.ShieldActive) _shield.BlockElapsedSec += dt;
            else _shield.BlockStamina = MathF.Min(ShieldParryState.MaxStamina, _shield.BlockStamina + 18f * dt);
        }

        private void FlushMultiMeshes()
        {
            if (_arrowMm == null) return;
            int ac = 0, ec = 0, tc = 0, cc = 0;
            for (var i = 0; i < MaxArrows; i++)
            {
                if (!_arrows[i].Active) continue;
                var basis = Basis.LookingAt(_arrows[i].Dir.LengthSquared() > 1e-4f ? _arrows[i].Dir : Vector3.Forward, Vector3.Up) * Basis.FromScale(new Vector3(0.03f, 0.03f, _arrows[i].IsCrossbow ? 0.52f : 0.78f));
                _arrowMm.SetInstanceTransform(ac, new Transform3D(basis, _arrows[i].Pos));
                _arrowMm.SetInstanceColor(ac++, (_arrows[i].IsCrossbow ? ColBoltSteel : ColArrowWood).SrgbToLinear());
            }
            for (var i = 0; i < MaxExplosives; i++)
            {
                if (!_explosives[i].Active) continue;
                var sc = _explosives[i].IsRpg ? new Vector3(0.10f, 0.10f, 0.58f) : new Vector3(0.14f, 0.16f, 0.14f);
                _explosiveMm.SetInstanceTransform(ec, new Transform3D(Basis.FromScale(sc), _explosives[i].Pos));
                _explosiveMm.SetInstanceColor(ec++, (_explosives[i].IsRpg ? ColRocket : ColGrenade).SrgbToLinear());
            }
            for (var i = 0; i < MaxBlastRings; i++)
            {
                if (!_blasts[i].Active) continue;
                var r = MathF.Max(0.5f, _blasts[i].MaxRadiusM * (_blasts[i].AgeSec / 0.55f));
                _explosiveMm.SetInstanceTransform(ec, new Transform3D(Basis.FromScale(new Vector3(r * 2f, 0.35f, r * 2f)), _blasts[i].Pos));
                _explosiveMm.SetInstanceColor(ec++, ColBlastFire.SrgbToLinear());
            }
            for (var i = 0; i < MaxTraps; i++)
            {
                if (!_traps[i].Active) continue;
                var (sc, col) = _traps[i].Kind switch
                {
                    DeployedTrapKind.BearTrap => (new Vector3(0.45f, 0.08f, 0.45f), ColBearTrap),
                    DeployedTrapKind.SpikedBoard => (new Vector3(0.95f, 0.12f, 0.40f), ColSpikeBoard),
                    DeployedTrapKind.TripwireMine => (new Vector3(0.28f, 0.16f, 0.28f), ColMine),
                    _ => (new Vector3(0.32f, 0.18f, 0.18f), ColTinCan)
                };
                _trapMm.SetInstanceTransform(tc, new Transform3D(Basis.FromScale(sc), _traps[i].Pos));
                _trapMm.SetInstanceColor(tc++, col.SrgbToLinear());
            }
            for (var i = 0; i < MaxShellCasings; i++)
            {
                if (!_casings[i].Active) continue;
                var isShot = _casings[i].Caliber == ShellCasingCaliber.Shotgun12ga;
                var rot = Basis.FromEuler(new Vector3(0f, _casings[i].YawRad, 0f)) * Basis.FromScale(isShot ? new Vector3(0.025f, 0.025f, 0.07f) : new Vector3(0.015f, 0.015f, 0.045f));
                _casingMm.SetInstanceTransform(cc, new Transform3D(rot, _casings[i].Pos));
                _casingMm.SetInstanceColor(cc++, (isShot ? ColShotgunHull : ColBrass).SrgbToLinear());
            }
            _arrowMm.VisibleInstanceCount = ac; _explosiveMm.VisibleInstanceCount = ec;
            _trapMm.VisibleInstanceCount = tc; _casingMm.VisibleInstanceCount = cc;
        }

        private MultiMesh CreatePool(string name, int cap, float rough)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = new BoxMesh { Size = Vector3.One } };
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = rough }
            });
            return mm;
        }

        private void ClearPools()
        {
            Array.Clear(_arrows); Array.Clear(_explosives); Array.Clear(_blasts); Array.Clear(_traps); Array.Clear(_casings);
            ActiveCasingCount = 0; ActiveTrapCount = 0; ActiveArrowCount = 0; _casingCursor = 0;
        }

        private float SampleGroundY(float x, float z) => _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f;
        private Vector3 ResolvePlayerPos()
        {
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr)) return pr.GlobalPosition;
            var p = _host?.LastFrame?.Player;
            var x = p?.X ?? _host?.CityCenter.X ?? 0f; var z = p?.Z ?? _host?.CityCenter.Y ?? 0f;
            return new Vector3(x, SampleGroundY(x, z), z);
        }
        private void PlayCue(string cue, Vector3 pos) => (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.PlaySpatialCue(cue, pos);
    }
}
