// GodotHorseRidingSystem.cs — Milestone G37 Mounted Horse System wired directly to Tier-1 Zombera.Riding.
// Runs HorseModel.Advance, TerrainRules.Evaluate, TrampleRules, ContactDamage, gait speeds (3.2/6.5/10.5/15.5 m/s),
// 1.45x mounted melee bonus, 35 kg saddlebag, hitching, and an articulated 3D horse rig with animated legs.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Riding;

namespace Zombera.GodotSpike
{
    public sealed class GodotHorseRidingSystem
    {
        public const float WalkSpeedMps = 3.2f;
        public const float TrotSpeedMps = 6.5f;
        public const float CanterSpeedMps = 10.5f;
        public const float GallopSpeedMps = 15.5f;
        public const float MountedChargeMeleeBonus = 1.45f;
        public const float MountInteractRadiusM = 5.5f;

        private const float HorseHalfWidthM = 0.55f;
        private const float HorseHalfLengthM = 1.30f;
        private const float TrampleCooldownSec = 0.8f;
        private const int DustPipCount = 6;

        private readonly HorseTuning _tuning = CreateG37Tuning();
        private readonly RidingSkillEffects _ridingEffects = CreateG37Effects();
        private readonly Dictionary<int, float> _trampleCooldowns = new(16);
        private readonly List<int> _cooldownKeyBuf = new(16);
        private readonly List<TrampleHitEvent> _recentTramples = new(8);
        private readonly Node3D[] _legPivots = new Node3D[4];
        private readonly GodotMountedGaitHud _gaitHud = new();

        private ZomberaMain _host;
        private Node3D _root;
        private Node3D _bodyRig;
        private MultiMesh _dustMesh;
        private Node3D _saddleNode;
        private bool _loadedGlb, _saddleLoadedGlb;
        private bool _pendingGaitUp, _pendingGaitDown, _pendingHardHalt;
        private float _hoofAudioAccum;
        private int _totalTrampleHits;

        public HorseEntity ActiveHorse { get; } = new();
        public bool IsMounted => ActiveHorse.IsMounted;
        public bool LoadedGlb => _loadedGlb;
        public bool SaddleLoadedGlb => _saddleLoadedGlb;
        public int TotalTrampleHits => _totalTrampleHits;
        public IReadOnlyList<TrampleHitEvent> RecentTramples => _recentTramples;
        public HorseTuning Tuning => _tuning;
        public RidingSkillEffects SkillEffects => _ridingEffects;

        public float GetMountedMeleeMultiplier() =>
            !ActiveHorse.IsMounted ? 1.0f : (ActiveHorse.Gait >= HorseGait.Canter ? MountedChargeMeleeBonus : 1.15f);

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            var center = ResolveSpawnAnchor(host);
            InitHorseState(ActiveHorse, center.X, SampleGroundY(center.X, center.Y), center.Y, 35f);
            BuildHorseVisuals(host);
            _gaitHud.Initialize(host);
            SyncVisualTransform(0f);
            _gaitHud.Sync(ActiveHorse, host);
        }

        public void Update(float dt)
        {
            if (_host == null || dt <= 0f) return;
            var clampedDt = MathF.Min(dt, 0.1f);
            TickTrampleCooldowns(clampedDt);
            if (ActiveHorse.IsMounted) StepMountedHorse(clampedDt);
            else StepIdleHorse(clampedDt);
            SyncVisualTransform(clampedDt);
            _gaitHud.Sync(ActiveHorse, _host);
            UpdateHorseAudio(clampedDt);
        }

        public bool HandleInput(InputEvent @event, bool isPlaying)
        {
            if (!isPlaying || @event is not InputEventKey key || !key.Pressed || key.Echo) return false;
            if (key.Keycode == Key.H) { if (key.ShiftPressed) { ToggleHitch(); return true; } return TryToggleMount(); }
            if (!ActiveHorse.IsMounted) return false;
            if (key.Keycode == Key.Shift) { _pendingGaitUp = true; return true; }
            if (key.Keycode == Key.Ctrl) { _pendingGaitDown = true; return true; }
            if (key.Keycode == Key.Space) { _pendingHardHalt = true; return true; }
            return false;
        }

        public bool TryToggleMount()
        {
            if (ActiveHorse.IsMounted) { Dismount(); return true; }
            var p = ResolvePlayerPosition();
            var dx = p.X - ActiveHorse.Position.X; var dz = p.Z - ActiveHorse.Position.Z;
            if (dx * dx + dz * dz > MountInteractRadiusM * MountInteractRadiusM) return false;
            Mount();
            return true;
        }

        public void Mount()
        {
            ActiveHorse.HitchedAt = null; ActiveHorse.IsMounted = true;
            if (ActiveHorse.SimState.Gait == HorseGait.Halt) ActiveHorse.SimState.Gait = HorseGait.Walk;
            ActiveHorse.Gait = ActiveHorse.SimState.Gait;
        }

        public void Dismount()
        {
            ActiveHorse.IsMounted = false; ActiveHorse.SimState.Gait = HorseGait.Halt;
            ActiveHorse.SimState.Speed = 0f; ActiveHorse.Gait = HorseGait.Halt; ActiveHorse.Speed = 0f;
        }

        public bool ToggleHitch()
        {
            if (ActiveHorse.IsMounted) Dismount();
            if (ActiveHorse.IsHitched) { ActiveHorse.HitchedAt = null; return false; }
            ActiveHorse.HitchedAt = ActiveHorse.Position;
            return true;
        }

        public void ApplyContactDamage(float rawDamage, out float horseDamage, out float riderDamage)
        {
            ContactDamage.Split(rawDamage, _tuning, in ActiveHorse.SimHealth, out horseDamage, out riderDamage);
            ActiveHorse.SimHealth.Apply(horseDamage);
            ActiveHorse.Health = ActiveHorse.SimHealth.Current;
        }

        public void Dispose() { _gaitHud.Dispose(); _root?.QueueFree(); _root = null; _bodyRig = null; _dustMesh = null; _host = null; }

        public void RunSelfTest(out bool gaitsOk, out bool saddlebagOk, out float mountedBonus, out bool trampleOk)
        {
            var testHorse = new HorseEntity();
            InitHorseState(testHorse, 0f, 0f, 0f, 0f);
            testHorse.IsMounted = true;

            var walkSpd = StepGaitToSteady(ref testHorse.SimState, HorseGait.Walk, 2.5f);
            var trotSpd = StepGaitToSteady(ref testHorse.SimState, HorseGait.Trot, 2.5f);
            var canterSpd = StepGaitToSteady(ref testHorse.SimState, HorseGait.Canter, 2.5f);
            var stamBefore = testHorse.SimState.Stamina;
            var gallopSpd = StepGaitToSteady(ref testHorse.SimState, HorseGait.Gallop, 3.0f);
            var stamAfter = testHorse.SimState.Stamina;

            var steepSample = new TerrainSample { SlopeDegrees = 29f, GroundKnown = true };
            var steepVerdict = TerrainRules.Evaluate(in steepSample, _tuning);
            gaitsOk = walkSpd > 2.8f && trotSpd > walkSpd + 2.0f && canterSpd > trotSpd + 2.5f
                && gallopSpd > canterSpd + 3.0f && stamAfter < stamBefore
                && !steepVerdict.Blocked && steepVerdict.SpeedMultiplier < 0.9f;

            var add1 = testHorse.TryAddSaddlebagItem("ammo_556", "5.56mm Box", 4, 2.5f);
            var add2 = testHorse.TryAddSaddlebagItem("ration_pack", "MRE Case", 5, 4.0f);
            var rejectOver = !testHorse.TryAddSaddlebagItem("generator_part", "Alternator", 1, 10.0f);
            var rem1 = testHorse.TryRemoveSaddlebagItem("ammo_556", 2);
            var addAfterRem = testHorse.TryAddSaddlebagItem("medkit", "Field Medkit", 1, 4.0f);
            saddlebagOk = add1 && add2 && rejectOver && rem1 && addAfterRem && testHorse.SaddlebagUsedKg <= 35f;

            testHorse.Gait = HorseGait.Gallop;
            mountedBonus = testHorse.IsMounted && testHorse.Gait >= HorseGait.Canter ? MountedChargeMeleeBonus : 1.0f;

            var canTrample = TrampleRules.CanTrample(HorseGait.Gallop, gallopSpd, _tuning);
            var hitFront = TrampleRules.InFrontHalfSwept(0f, 1.0f, 0f, 0f, 0f, 2.5f, 0f, HorseHalfWidthM, HorseHalfLengthM, _tuning.ContactPadding);
            var tDmg = TrampleRules.Damage(gallopSpd, _tuning);
            var tKb = TrampleRules.KnockbackSpeed(gallopSpd, _tuning);
            trampleOk = canTrample && hitFront && tDmg > 20f && tKb > 5f;
        }

        private float StepGaitToSteady(ref HorseState state, HorseGait targetGait, float seconds)
        {
            state.Gait = targetGait;
            var input = new HorseInput();
            var verdict = TerrainVerdict.Open;
            var steps = (int)MathF.Ceiling(seconds / 0.05f);
            for (var i = 0; i < steps; i++)
                HorseModel.Advance(ref state, in input, _tuning, in _ridingEffects, in verdict, 0.05f);
            return state.Speed;
        }

        private void StepMountedHorse(float dt)
        {
            var prevX = ActiveHorse.SimState.X;
            var prevZ = ActiveHorse.SimState.Z;
            var input = new HorseInput
            {
                GaitUp = _pendingGaitUp,
                GaitDown = _pendingGaitDown,
                Steer = ReadSteerInput(),
                HardHalt = _pendingHardHalt
            };
            _pendingGaitUp = false; _pendingGaitDown = false; _pendingHardHalt = false;
            var verdict = EvaluateTerrainAhead(ActiveHorse.SimState.X, ActiveHorse.SimState.Z, ActiveHorse.SimState.YawDegrees);
            HorseModel.Advance(ref ActiveHorse.SimState, in input, _tuning, in _ridingEffects, in verdict, dt);
            CopySimStateToEntity(ActiveHorse);
            ScanZombieTramples(prevX, prevZ);
        }

        private void StepIdleHorse(float dt)
        {
            var input = new HorseInput { HardHalt = true };
            var verdict = TerrainVerdict.Open;
            HorseModel.Advance(ref ActiveHorse.SimState, in input, _tuning, in _ridingEffects, in verdict, dt);
            CopySimStateToEntity(ActiveHorse);
        }

        private void ScanZombieTramples(float prevX, float prevZ)
        {
            _recentTramples.Clear();
            var zombies = _host?.LastFrame?.Zombies;
            if (zombies == null || !TrampleRules.CanTrample(ActiveHorse.Gait, ActiveHorse.Speed, _tuning)) return;

            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                if (!TrampleRules.IsValidHit(true, false, false, _trampleCooldowns.ContainsKey(z.Id))) continue;
                var hit = TrampleRules.InFrontHalfSwept(
                    z.X, z.Z, prevX, prevZ, ActiveHorse.SimState.X, ActiveHorse.SimState.Z,
                    ActiveHorse.SimState.YawDegrees, HorseHalfWidthM, HorseHalfLengthM, _tuning.ContactPadding);
                if (!hit) continue;

                var dmg = TrampleRules.Damage(ActiveHorse.Speed, _tuning);
                var kb = TrampleRules.KnockbackSpeed(ActiveHorse.Speed, _tuning);
                ActiveHorse.SimState.Speed = TrampleRules.SpeedAfterHit(ActiveHorse.SimState.Speed, _tuning);
                ActiveHorse.Speed = ActiveHorse.SimState.Speed;
                _trampleCooldowns[z.Id] = TrampleCooldownSec;
                _totalTrampleHits++;
                _recentTramples.Add(new TrampleHitEvent(z.Id, dmg, kb, new Vector3(z.X, z.Y, z.Z)));
                PlaySpatialAudio("melee_hit", new Vector3(z.X, z.Y, z.Z), 0.85f);
            }
        }

        private void TickTrampleCooldowns(float dt)
        {
            if (_trampleCooldowns.Count == 0) return;
            _cooldownKeyBuf.Clear();
            foreach (var k in _trampleCooldowns.Keys) _cooldownKeyBuf.Add(k);
            for (var i = 0; i < _cooldownKeyBuf.Count; i++)
            {
                var key = _cooldownKeyBuf[i];
                var rem = _trampleCooldowns[key] - dt;
                if (rem <= 0f) _trampleCooldowns.Remove(key);
                else _trampleCooldowns[key] = rem;
            }
        }

        private TerrainVerdict EvaluateTerrainAhead(float x, float z, float yawDeg)
        {
            var rad = yawDeg * (MathF.PI / 180f);
            var h0 = SampleGroundY(x, z);
            var h1 = SampleGroundY(x + MathF.Sin(rad) * 1.5f, z + MathF.Cos(rad) * 1.5f);
            var slopeDeg = MathF.Abs(MathF.Atan2(h1 - h0, 1.5f) * (180f / MathF.PI));
            var sample = new TerrainSample { SlopeDegrees = slopeDeg, GroundKnown = true };
            return TerrainRules.Evaluate(in sample, _tuning);
        }

        private void CopySimStateToEntity(HorseEntity horse)
        {
            horse.Position = new Vector3(horse.SimState.X, SampleGroundY(horse.SimState.X, horse.SimState.Z), horse.SimState.Z);
            horse.Yaw = horse.SimState.YawDegrees * (MathF.PI / 180f);
            horse.Speed = horse.SimState.Speed;
            horse.Gait = horse.SimState.Gait;
            horse.Stamina = horse.SimState.Stamina;
            horse.Health = horse.SimHealth.Current;
        }

        private void BuildHorseVisuals(ZomberaMain host)
        {
            _root = new Node3D { Name = "G37_HorseCompanion" };
            host.AddChild(_root);
            _bodyRig = new Node3D { Name = "HorseRig" };
            _root.AddChild(_bodyRig);
            _loadedGlb = GodotBoughtGlbLoader.TryInstantiateNormalizedNode(
                host?.AssetPaths, "horses", "lp_horse", 1.85f, out var horseNode, castShadow: true);
            if (_loadedGlb && horseNode != null)
            {
                _bodyRig.AddChild(horseNode);
                _saddleLoadedGlb = GodotBoughtGlbLoader.TryInstantiateNormalizedNode(
                    host?.AssetPaths, "horses", "saddle_english", 0.48f, out _saddleNode, castShadow: false);
                if (_saddleLoadedGlb && _saddleNode != null)
                {
                    _saddleNode.Position = new Vector3(0f, 1.14f, 0.04f);
                    _bodyRig.AddChild(_saddleNode);
                }
            }
            else
            {
                _loadedGlb = GodotCompanionVisuals.TryAttachExternalGlb(host, _bodyRig, "*horse*.glb");
                if (!_loadedGlb) GodotCompanionVisuals.BuildProceduralHorse(_bodyRig, _legPivots);
            }
            _dustMesh = GodotCompanionVisuals.CreateColoredPipMultiMesh(
                _root, "HoofDust", DustPipCount, 0.14f, new Color(0.62f, 0.54f, 0.44f, 0.45f), false, out _);
        }

        private void SyncVisualTransform(float dt)
        {
            if (_root == null) return;
            _root.Position = ActiveHorse.Position;
            var spd = ActiveHorse.Speed;
            if (spd > 0.2f) ActiveHorse.StridePhase += dt * (4.5f + spd * 0.85f);
            else ActiveHorse.StridePhase += dt * 1.4f;

            if (_loadedGlb)
            {
                var moveRatio = MathF.Min(1f, spd / GallopSpeedMps);
                var bobY = moveRatio > 0.03f
                    ? MathF.Abs(MathF.Sin(ActiveHorse.StridePhase)) * (0.04f + 0.11f * moveRatio)
                    : MathF.Sin(ActiveHorse.StridePhase) * 0.012f;
                var pitchX = moveRatio > 0.03f
                    ? MathF.Sin(ActiveHorse.StridePhase * 2f) * (0.025f + 0.065f * moveRatio)
                    : MathF.Sin(ActiveHorse.StridePhase) * 0.015f;
                var swayZ = moveRatio > 0.03f ? MathF.Cos(ActiveHorse.StridePhase) * 0.025f * moveRatio : 0f;
                _bodyRig.Position = new Vector3(0f, bobY, 0f);
                _bodyRig.Rotation = new Vector3(pitchX, ActiveHorse.Yaw, swayZ);
            }
            else
            {
                _bodyRig.Position = Vector3.Zero;
                _bodyRig.Rotation = new Vector3(0f, ActiveHorse.Yaw, 0f);
                var amp = MathF.Min(0.68f, spd * 0.055f);
                for (var i = 0; i < 4; i++)
                {
                    if (_legPivots[i] == null) continue;
                    var phaseOffset = (i == 0 || i == 3) ? 0f : MathF.PI;
                    _legPivots[i].Rotation = new Vector3(MathF.Sin(ActiveHorse.StridePhase + phaseOffset) * amp, 0f, 0f);
                }
            }
            UpdateDustPips(spd);
        }

        private void UpdateDustPips(float speed)
        {
            if (_dustMesh == null) return;
            var active = speed >= CanterSpeedMps * 0.7f;
            var sin = MathF.Sin(ActiveHorse.Yaw);
            var cos = MathF.Cos(ActiveHorse.Yaw);
            for (var i = 0; i < DustPipCount; i++)
            {
                if (!active) { _dustMesh.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), Vector3.Zero)); continue; }
                var t = (ActiveHorse.StridePhase * 0.35f + i / (float)DustPipCount) % 1f;
                var back = 0.8f + t * 2.4f;
                var side = (i % 2 == 0 ? -0.25f : 0.25f) * (1f + t);
                var pos = new Vector3(-sin * back + cos * side, 0.12f + t * 0.35f, -cos * back - sin * side);
                var sc = MathF.Max(0.05f, (1f - t) * 1.1f);
                _dustMesh.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(new Vector3(sc, sc, sc)), pos));
            }
        }

        private void UpdateHorseAudio(float dt)
        {
            if (!ActiveHorse.IsMounted) return;
            var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var spatial = pt?.AudioBridge?.Spatial3D;
            if (spatial == null) return;
            spatial.UpdateEngine(ActiveHorse.Speed > 0.3f, true, ActiveHorse.Position, ActiveHorse.Speed * 3.6f, dt);
            if (ActiveHorse.Speed < 0.5f) return;
            _hoofAudioAccum += dt * (1.2f + ActiveHorse.Speed * 0.28f);
            if (_hoofAudioAccum < 1f) return;
            _hoofAudioAccum = 0f;
            spatial.PlaySpatialCue("hoof_step", ActiveHorse.Position, 0.9f + MathF.Min(0.35f, ActiveHorse.Speed * 0.02f));
        }

        private void PlaySpatialAudio(string cue, Vector3 pos, float pitch) =>
            (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.Spatial3D?.PlaySpatialCue(cue, pos, pitch);

        private Vector2 ResolveSpawnAnchor(ZomberaMain host)
        {
            var p = host.LastFrame?.Player;
            return new Vector2((p?.X ?? host.CityCenter.X) + 3.2f, (p?.Z ?? host.CityCenter.Y) + 1.8f);
        }

        private Vector3 ResolvePlayerPosition()
        {
            var p = _host?.LastFrame?.Player;
            if (p != null) return new Vector3(p.X, SampleGroundY(p.X, p.Z), p.Z);
            var c = _host?.CameraController?.TargetXZ ?? Vector2.Zero;
            return new Vector3(c.X, SampleGroundY(c.X, c.Y), c.Y);
        }

        private float SampleGroundY(float x, float z) => _host?.WorldScene?.Terrain.Sample(x, z) ?? 0f;

        private static float ReadSteerInput()
        {
            var left = Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left);
            var right = Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right);
            return (right ? 1f : 0f) - (left ? 1f : 0f);
        }

        private static void InitHorseState(HorseEntity horse, float x, float y, float z, float yawDeg)
        {
            horse.Position = new Vector3(x, y, z);
            horse.Yaw = yawDeg * (MathF.PI / 180f);
            horse.SimState = new HorseState { X = x, Z = z, YawDegrees = yawDeg, Speed = 0f, Gait = HorseGait.Halt, Stamina = 100f };
            horse.SimHealth = new HorseHealth(300f);
            horse.Health = horse.SimHealth.Current;
            horse.MaxHealth = horse.SimHealth.Max;
            horse.Stamina = horse.SimState.Stamina;
        }

        private static HorseTuning CreateG37Tuning() => new()
        {
            WalkSpeed = WalkSpeedMps, TrotSpeed = TrotSpeedMps, CanterSpeed = CanterSpeedMps,
            Acceleration = 5.5f, Deceleration = 7.0f,
            TrampleMinimumSpeed = 8.0f, TrampleDamagePerMps = 4.2f, TrampleKnockbackPerMps = 1.1f
        };

        private static RidingSkillEffects CreateG37Effects()
        {
            var baseFx = RidingSkillEffects.ForLevel(60);
            var scale = baseFx.GallopTopSpeed > 0.1f ? GallopSpeedMps / baseFx.GallopTopSpeed : 1f;
            return baseFx.WithGallopSpeedScale(scale);
        }
    }
}
