// GodotGoreAndRagdollSystem.cs — Milestone G32/L13: 5-zone dismemberment (Head, LeftArm, RightArm,
// LeftLeg, RightLeg), dynamic blood/wetness/infection shader controller (modular_character_gore.gdshader),
// pooled severed limb ballistics with blood trails, closed arterial stumps + bone-marrow cores,
// expanding ground blood pools (128 ring-buffer cap), and 16-cap terrain-settling ragdolls.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotGoreAndRagdollSystem
    {
        public const int GoreZoneCount = 5;
        public const int MaxSeveredLimbs = 48;
        public const int MaxStumpMarkers = 64;
        public const int MaxBloodDecals = 128;
        public const int MaxSprayDroplets = 96;
        public const int MaxActiveRagdolls = 16;
        private const string GoreShaderResPath = "res://shaders/modular_character_gore.gdshader";

        private readonly Dictionary<int, ActorGoreState> _actorStates = new(128);
        private readonly SeveredLimbPiece[] _limbs = new SeveredLimbPiece[MaxSeveredLimbs];
        private readonly ArticulatedRagdoll[] _ragdolls = new ArticulatedRagdoll[MaxActiveRagdolls];
        private readonly Func<float, float, float> _groundSampler;
        private readonly Func<float, float, float> _splatterGroundSampler;

        private ZomberaMain _host;
        private LoadedWorldSimScene _scene;
        private GodotWalkableSurfaceSampler _walkableSurface;
        private Node3D _root;
        private Shader _goreShader;
        private ShaderMaterial _sharedMaterial;
        private float _currentWetness;
        private int _limbCursor;
        private int _ragdollCursor;
        private int _totalLimbsSpawned;

        public Shader GoreShader => _goreShader;
        public ShaderMaterial SharedGoreMaterial => _sharedMaterial;
        public float CurrentWetness => _currentWetness;
        public int TrackedActorCount => _actorStates.Count;
        public int TotalLimbsSpawned => _totalLimbsSpawned;

        public GodotGoreAndRagdollSystem()
        {
            _groundSampler = SampleGroundY;
            _splatterGroundSampler = SampleSplatterGroundY;
            for (var i = 0; i < _limbs.Length; i++) _limbs[i] = new SeveredLimbPiece();
            for (var i = 0; i < _ragdolls.Length; i++) _ragdolls[i] = new ArticulatedRagdoll();
        }

        public void Initialize(ZomberaMain host, LoadedWorldSimScene scene)
        {
            _host = host;
            _scene = scene;
            _walkableSurface = (host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            _root = new Node3D { Name = "ZomberaGoreAndRagdollSystem" };
            host?.AddChild(_root);
            LoadAndValidateGoreShader();
            BuildGoreMultiMeshes(_root);
        }

        public void Update(float dt, WeatherPreset weather)
        {
            if (dt <= 0f) return;
            SyncWeatherWetness(weather);
            StepSeveredLimbs(dt);
            TickSprayDroplets(dt);
            TickStumpCoagulation(dt);
            if (_host?.StainTimersPaused != true) TickExpandingBloodPools(dt);
            StepArticulatedRagdolls(dt);
            FlushAllVfxMultiMeshes();
        }

        public ActorGoreState GetOrCreateActorState(int actorId, float infectedProgress = 0.85f)
        {
            if (!_actorStates.TryGetValue(actorId, out var st))
            {
                st = new ActorGoreState
                {
                    ActorId = actorId,
                    InfectedProgress = Math.Clamp(infectedProgress, 0f, 1f),
                    Wetness = _currentWetness
                };
                _actorStates[actorId] = st;
            }
            return st;
        }

        public ActorGoreState ApplyTurningVisuals(int actorId, float infectedProgress, float bloodAmount, float wetness = -1f)
        {
            var st = GetOrCreateActorState(actorId, infectedProgress);
            st.InfectedProgress = Math.Clamp(infectedProgress, 0f, 1f);
            st.BloodAmount = Math.Clamp(bloodAmount, 0f, 1f);
            st.Wetness = wetness >= 0f ? Math.Clamp(wetness, 0f, 1f) : _currentWetness;
            ApplyStateToShaderMaterial(_sharedMaterial, st);
            return st;
        }

        public int TriggerGoreBloodBurst(Vector3 worldPos, Vector3 hitDir, GoreZone zone, bool isSever)
        {
            var kind = ResolveBurstKind(isSever, zone, heavyOrExplosive: isSever, damage: isSever ? 75f : 35f);
            var count = ResolveBurstCount(kind);
            var cutDir = isSever ? (hitDir + GoreZoneGeometry.ResolveStumpCutNormal(zone) * 0.45f) : hitDir;
            return SpawnArterialBurst(worldPos, cutDir, count, kind);
        }

        public int SpawnClosedStumpVisual(Vector3 worldPos, GoreZone zone, Vector3? cutNormal = null)
        {
            var normZone = NormalizeSingleZone(zone);
            if (normZone == GoreZone.None) return _activeStumpCount;
            SpawnStumpMarker(worldPos, normZone, cutNormal);
            return _activeStumpCount;
        }

        public GoreHitResult ApplyHitGore(
            int actorId, Vector3 worldPos, Vector3 hitDir, float damage,
            GoreZone targetZone, bool heavyOrExplosive, bool lethal = false, float infectedProgress = 0.85f)
        {
            var st = GetOrCreateActorState(actorId, infectedProgress);
            st.HitCount++;
            st.Wetness = _currentWetness;
            st.BloodAmount = Math.Clamp(st.BloodAmount + MathF.Max(0.08f, damage / 115f), 0f, 1f);

            var dir = hitDir.LengthSquared() > 1e-4f ? hitDir.Normalized() : Vector3.Forward;
            var zone = NormalizeSingleZone(targetZone);
            var canSever = zone != GoreZone.None && !st.IsZoneSevered(zone) && (lethal || (heavyOrExplosive && damage >= 40f));

            var burstKind = ResolveBurstKind(canSever, zone, heavyOrExplosive, damage);
            var droplets = SpawnArterialBurst(worldPos, dir, ResolveBurstCount(burstKind), burstKind);
            var severedNow = GoreZone.None;
            if (canSever)
            {
                st.SeveredZones |= zone;
                severedNow = zone;
                st.BloodAmount = MathF.Max(st.BloodAmount, zone == GoreZone.Head ? 0.78f : 0.58f);
                SpawnSeveredLimb(zone, worldPos, dir, st.InfectedProgress);
                SpawnStumpMarker(worldPos, zone, GoreZoneGeometry.ResolveStumpCutNormal(zone));
                RecordBloodDecal(worldPos, GoreZoneGeometry.ResolveDecalRadius(zone), zone == GoreZone.Head ? 1.7f : 1.4f, dir);
            }
            else
            {
                RecordBloodDecal(worldPos, 0.36f, 1.0f, dir);
            }

            var triggerRagdoll = (lethal || severedNow == GoreZone.Head) && !st.IsRagdolling;
            if (triggerRagdoll)
            {
                st.IsRagdolling = true;
                SpawnArticulatedRagdoll(actorId, worldPos, dir, st.SeveredZones, st.InfectedProgress);
                RecordBloodDecal(worldPos + dir * 0.45f, 0.92f, 1.8f, dir);
            }

            ApplyStateToShaderMaterial(_sharedMaterial, st);
            return new GoreHitResult(actorId, severedNow, st.SeveredZones, st.BloodAmount, triggerRagdoll, droplets, true);
        }

        public void SyncWeatherWetness(WeatherPreset weather)
        {
            var target = weather switch
            {
                WeatherPreset.Storm => 0.85f,
                WeatherPreset.Overcast => 0.28f,
                _ => 0f
            };
            if (MathF.Abs(target - _currentWetness) < 0.005f) return;
            _currentWetness = target;
            foreach (var kv in _actorStates) kv.Value.Wetness = target;
            _sharedMaterial?.SetShaderParameter("wetness", target);
            _decalsDirty = true;
            _stumpsDirty = true;
        }

        public static void ApplyStateToShaderMaterial(ShaderMaterial mat, ActorGoreState st)
        {
            if (mat == null || st == null) return;
            mat.SetShaderParameter("body_hide_mask", st.BodyHideMask);
            mat.SetShaderParameter("severed_zone_mask", (uint)st.SeveredZones);
            mat.SetShaderParameter("blood_amount", st.BloodAmount);
            mat.SetShaderParameter("infected_progress", st.InfectedProgress);
            mat.SetShaderParameter("wetness", st.Wetness);
        }

        public static void ApplyTurningVisualsToMaterial(
            ShaderMaterial mat, float infectedProgress, float bloodAmount,
            GoreZone severedMask = GoreZone.None, float wetness = 0f)
        {
            if (mat == null) return;
            mat.SetShaderParameter("severed_zone_mask", (uint)severedMask);
            mat.SetShaderParameter("infected_progress", Math.Clamp(infectedProgress, 0f, 1f));
            mat.SetShaderParameter("blood_amount", Math.Clamp(bloodAmount, 0f, 1f));
            mat.SetShaderParameter("wetness", Math.Clamp(wetness, 0f, 1f));
        }

        public int ActiveSeveredLimbCount
        {
            get { var c = 0; for (var i = 0; i < _limbs.Length; i++) if (_limbs[i].Active) c++; return c; }
        }

        public int ActiveRagdollCount
        {
            get { var c = 0; for (var i = 0; i < _ragdolls.Length; i++) if (_ragdolls[i].Active) c++; return c; }
        }

        public void ClearAll()
        {
            _actorStates.Clear();
            for (var i = 0; i < _limbs.Length; i++) _limbs[i].Active = false;
            for (var i = 0; i < _ragdolls.Length; i++) _ragdolls[i].Active = false;
            _limbCursor = _ragdollCursor = _totalLimbsSpawned = 0;
            ClearVfxArrays();
        }

        public GoreSelfTestResult RunHeadlessSelfTest()
        {
            ClearAll();
            var shaderOk = ValidateShaderContract();
            var anchor = _host?.CityCenter ?? Vector2.Zero;
            var gy = SampleGroundY(anchor.X, anchor.Y);
            var hitOrigin = new Vector3(anchor.X, gy + 1.35f, anchor.Y);

            // 1. Verify all 5 zones & sacred intact head before explicit head sever.
            var (severMaskOk, sacredHeadOk) = VerifyFiveZoneSeverSequence(hitOrigin);
            var limbsSpawned = _totalLimbsSpawned;
            var initialPoolRadius = _decals[0].Radius;

            // 2. Step ballistic physics, closed stumps, expanding blood pools & ragdoll beyond 2.2s freeze.
            for (var i = 0; i < 60; i++) Update(0.05f, WeatherPreset.Storm);
            var limbSettledOk = limbsSpawned >= GoreZoneCount && _limbs[0].Settled
                && MathF.Abs(_limbs[0].Position.Y - (SampleGroundY(_limbs[0].Position.X, _limbs[0].Position.Z) + _limbs[0].GroundOffsetY)) < 0.05f;
            var ragdollFreezeOk = _ragdolls[0].Active && _ragdolls[0].Frozen && _ragdolls[0].AgeSec >= ArticulatedRagdoll.FreezeAfterSec;
            var poolsExpandOk = VerifySettledBloodStain(initialPoolRadius);
            var stumpsClosedOk = _activeStumpCount >= GoreZoneCount
                && _stumpMm != null && _stumpMm.VisibleInstanceCount >= GoreZoneCount
                && _stumpBoneMm != null && _stumpBoneMm.VisibleInstanceCount >= GoreZoneCount;

            // 3. Verify blood decal ring buffer strictly enforces 128-decal cap.
            for (var d = 0; d < 140; d++) RecordBloodDecal(new Vector3(anchor.X + (d % 12), gy, anchor.Y + (d / 12)), 0.4f);
            FlushAllVfxMultiMeshes();
            var decalsActive = _activeDecalCount;
            var decalsCapOk = decalsActive == MaxBloodDecals && _decalMm?.VisibleInstanceCount == MaxBloodDecals
                && UsesSharedSplatterMaterial();

            ClearAll();
            var ok = shaderOk && severMaskOk && sacredHeadOk && limbsSpawned >= GoreZoneCount
                && limbSettledOk && ragdollFreezeOk && decalsCapOk && poolsExpandOk && stumpsClosedOk;
            return new GoreSelfTestResult(
                ok, GoreZoneCount, severMaskOk, limbsSpawned, limbSettledOk,
                decalsActive, ragdollFreezeOk, shaderOk, poolsExpandOk, stumpsClosedOk, sacredHeadOk);
        }

        private bool VerifySettledBloodStain(float initialRadius)
        {
            ref var stain = ref _decals[0];
            if (!stain.Active || stain.Radius <= initialRadius + 0.12f || stain.AgeSec <= stain.ExpandSec ||
                stain.AgeSec >= GodotBloodSplatter.DryAfterSeconds) return false;
            var spreadRadius = stain.Radius;
            TickExpandingBloodPools(60f);
            return stain.Active && stain.AgeSec == GodotBloodSplatter.DryAfterSeconds && stain.Radius == spreadRadius;
        }

        private (bool SeverMaskOk, bool SacredHeadOk) VerifyFiveZoneSeverSequence(Vector3 hitOrigin)
        {
            const int testActor = 9001;
            var h1 = ApplyHitGore(testActor, hitOrigin, new Vector3(1f, 0.2f, 0.4f), 65f, GoreZone.LeftArm, heavyOrExplosive: true, lethal: false);
            var h2 = ApplyHitGore(testActor, hitOrigin, new Vector3(-0.8f, 0.2f, 0.3f), 65f, GoreZone.RightArm, heavyOrExplosive: true, lethal: false);
            var h3 = ApplyHitGore(testActor, hitOrigin, new Vector3(0.5f, 0.1f, -0.7f), 70f, GoreZone.LeftLeg, heavyOrExplosive: true, lethal: false);
            var h4 = ApplyHitGore(testActor, hitOrigin, new Vector3(-0.6f, 0.1f, 0.8f), 70f, GoreZone.RightLeg, heavyOrExplosive: true, lethal: false);

            var st = GetOrCreateActorState(testActor);
            var sacredHeadOk = !st.IsZoneSevered(GoreZone.Head) && st.SeveredCount == 4 && !st.IsRagdolling;

            var h5 = ApplyHitGore(testActor, hitOrigin, new Vector3(0.4f, 0.3f, -0.9f), 120f, GoreZone.Head, heavyOrExplosive: true, lethal: true);
            var severMaskOk = st.SeveredZones == GoreZone.All && st.SeveredCount == GoreZoneCount
                && h1.SeveredNow == GoreZone.LeftArm && h2.SeveredNow == GoreZone.RightArm
                && h3.SeveredNow == GoreZone.LeftLeg && h4.SeveredNow == GoreZone.RightLeg
                && h5.SeveredNow == GoreZone.Head && h5.TriggeredRagdoll;
            return (severMaskOk, sacredHeadOk);
        }

        public bool ValidateShaderContract()
        {
            var raw = _goreShader?.Code;
            if (string.IsNullOrWhiteSpace(raw) || _sharedMaterial == null) return false;
            var code = StripLineComments(raw);
            var hasCoreUniforms = code.Contains("body_hide_mask", StringComparison.Ordinal)
                && code.Contains("severed_zone_mask", StringComparison.Ordinal)
                && code.Contains("blood_amount", StringComparison.Ordinal)
                && code.Contains("infected_progress", StringComparison.Ordinal)
                && code.Contains("wetness", StringComparison.Ordinal)
                && code.Contains("dark_stump_color", StringComparison.Ordinal)
                && code.Contains("mod(", StringComparison.Ordinal);
            var hasUprightSacredHead = code.Contains("mesh_to_actor", StringComparison.Ordinal)
                && code.Contains("body_height", StringComparison.Ordinal)
                && code.Contains("0.79", StringComparison.Ordinal)
                && code.Contains("use_spatial_sever_fallback", StringComparison.Ordinal);
            var bansBadOps = !code.Contains("NORMAL_MAP", StringComparison.Ordinal)
                && !code.Contains("dFdx", StringComparison.Ordinal)
                && !code.Contains("dFdy", StringComparison.Ordinal);
            return hasCoreUniforms && hasUprightSacredHead && bansBadOps;
        }

        private static string StripLineComments(string src)
        {
            var lines = src.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var idx = lines[i].IndexOf("//", StringComparison.Ordinal);
                if (idx >= 0) lines[i] = lines[i].Substring(0, idx);
            }
            return string.Join('\n', lines);
        }

        private void LoadAndValidateGoreShader()
        {
            if (ResourceLoader.Exists(GoreShaderResPath))
                _goreShader = ResourceLoader.Load<Shader>(GoreShaderResPath);
            if (_goreShader == null)
            {
                var absPath = ProjectSettings.GlobalizePath(GoreShaderResPath);
                if (File.Exists(absPath)) _goreShader = new Shader { Code = File.ReadAllText(absPath) };
            }
            if (_goreShader != null)
            {
                _sharedMaterial = new ShaderMaterial { Shader = _goreShader };
                _sharedMaterial.SetShaderParameter("body_hide_mask", 0u);
                _sharedMaterial.SetShaderParameter("severed_zone_mask", 0u);
                _sharedMaterial.SetShaderParameter("blood_amount", 0f);
                _sharedMaterial.SetShaderParameter("infected_progress", 0f);
                _sharedMaterial.SetShaderParameter("wetness", _currentWetness);
            }
        }

        private static GoreBurstKind ResolveBurstKind(bool canSever, GoreZone zone, bool heavyOrExplosive, float damage)
        {
            if (canSever && zone == GoreZone.Head) return GoreBurstKind.Decapitation;
            if (canSever && heavyOrExplosive && damage >= 95f) return GoreBurstKind.Explosive;
            if (canSever) return GoreBurstKind.LimbSever;
            return heavyOrExplosive || damage >= 45f ? GoreBurstKind.HeavyLaceration : GoreBurstKind.StandardHit;
        }

        private static int ResolveBurstCount(GoreBurstKind kind) => kind switch
        {
            GoreBurstKind.Explosive => 22,
            GoreBurstKind.Decapitation => 20,
            GoreBurstKind.LimbSever => 15,
            GoreBurstKind.HeavyLaceration => 10,
            _ => 6
        };

        private void SpawnSeveredLimb(GoreZone zone, Vector3 origin, Vector3 hitDir, float infected)
        {
            var slot = _limbCursor++ % MaxSeveredLimbs;
            var lateral = new Vector3(-hitDir.Z, 0f, hitDir.X) * (((slot & 1) == 0 ? 1f : -1f) * 0.9f);
            var impulse = hitDir * (zone == GoreZone.Head ? 4.4f : 3.5f) + lateral + new Vector3(0f, zone == GoreZone.Head ? 3.8f : 2.6f, 0f);
            var baseSkin = new Color(0.62f, 0.49f, 0.42f).Lerp(new Color(0.43f, 0.49f, 0.39f), infected);
            var bloodyLimbTint = baseSkin.Lerp(new Color(0.32f, 0.04f, 0.045f), 0.28f);
            _limbs[slot].Launch(zone, origin, impulse, bloodyLimbTint);
            _totalLimbsSpawned++;
            _limbsDirty = true;
        }

        private void SpawnArticulatedRagdoll(int actorId, Vector3 hitWorldPos, Vector3 hitDir, GoreZone severedMask, float infected)
        {
            var slot = _ragdollCursor++ % MaxActiveRagdolls;
            var gy = SampleGroundY(hitWorldPos.X, hitWorldPos.Z);
            var rootPos = new Vector3(hitWorldPos.X, gy, hitWorldPos.Z);
            var skin = new Color(0.64f, 0.50f, 0.42f).Lerp(new Color(0.43f, 0.49f, 0.39f), infected);
            var outfit = new Color(0.28f + (slot % 3) * 0.06f, 0.25f, 0.22f);
            _ragdolls[slot].Spawn(actorId, rootPos, hitDir, severedMask, skin, outfit);
            _ragdollsDirty = true;
        }

        private void StepSeveredLimbs(float dt)
        {
            for (var i = 0; i < _limbs.Length; i++)
            {
                if (!_limbs[i].Active) continue;
                var gy = SampleGroundY(_limbs[i].Position.X, _limbs[i].Position.Z);
                if (!_limbs[i].Step(dt, gy, out var bounced, out var trail)) continue;
                _limbsDirty = true;
                if (trail) SpawnSingleDroplet(_limbs[i].Position, _limbs[i].Velocity * 0.35f + new Vector3(0f, 0.5f, 0f));
                if (bounced) RecordBloodDecal(_limbs[i].Position, 0.42f, 1.2f, _limbs[i].Velocity);
            }
        }

        private void StepArticulatedRagdolls(float dt)
        {
            for (var i = 0; i < _ragdolls.Length; i++)
            {
                var rag = _ragdolls[i];
                if (!rag.Active || rag.Frozen) continue;
                if (!rag.Step(dt, _groundSampler)) continue;
                _ragdollsDirty = true;
                if (rag.Frozen && !rag.SettledPoolSpawned)
                {
                    rag.SettledPoolSpawned = true;
                    RecordBloodDecal(rag.PartPos[1], 0.96f, expandSec: 2.0f);
                }
            }
        }

        private static GoreZone NormalizeSingleZone(GoreZone zone)
        {
            if ((zone & GoreZone.Head) != 0) return GoreZone.Head;
            if ((zone & GoreZone.LeftArm) != 0) return GoreZone.LeftArm;
            if ((zone & GoreZone.RightArm) != 0) return GoreZone.RightArm;
            if ((zone & GoreZone.LeftLeg) != 0) return GoreZone.LeftLeg;
            if ((zone & GoreZone.RightLeg) != 0) return GoreZone.RightLeg;
            return GoreZone.None;
        }

        private float SampleGroundY(float x, float z) => _scene?.Terrain != null ? _scene.Terrain.Sample(x, z) : 0f;

        private float SampleSplatterGroundY(float x, float z) =>
            _walkableSurface?.SampleGroundY(_scene?.Terrain, x, z) ?? SampleGroundY(x, z);
    }
}
