// GodotStealthAndAdaptiveAudioSystem.cs — Milestone G39 (Lane A15):
// Stance-driven translucent ground noise-ring, zombie FOV/hearing '?'/'!' awareness pips,
// 6-surface footstep routing into GodotAudioBridge (G47), smooth volume-dB adaptive music
// crossfader (Calm -> Tension -> Combat -> Horde), and compact Crimson Stealth HUD pill.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

public sealed record StealthAudioSelfTestResult(
    bool Ok, bool CrouchNoiseOk, bool VisionConeOk, int Surfaces, bool MusicStatesOk)
{
    public string FormatSmokeLine() =>
        $"[StealthAudio] SelfTest={(Ok ? "PASS" : "FAIL")} CrouchNoiseOk={CrouchNoiseOk} " +
        $"VisionConeOk={VisionConeOk} Surfaces={Surfaces} MusicStatesOk={MusicStatesOk}";
}

public sealed class GodotStealthAndAdaptiveAudioSystem
{
    private const float ZombieScanRangeM = 36f;
    private const int MaxTrackedZombies = 48;

    private readonly GodotStealthRingAndPipsRenderer _renderer = new();
    private readonly GodotAdaptiveMusicCrossfader _music = new();
    private readonly GodotStealthHudPill _hudPill = new();
    private readonly Dictionary<int, ZombiePerception> _perceptions = new(MaxTrackedZombies);
    private readonly List<AlertedZombiePip> _activePips = new(MaxTrackedZombies);
    private readonly List<int> _staleIds = new(16);

    private ZomberaMain _host;
    private float _clockSec;
    private float _visualRadiusM = 2.5f;
    private float _pulseRadiusM;
    private float _pulseDecayRate = 12f;
    private float _gunshotPulseSec;
    private float _echoPhase01;
    private float _footstepAccumSec;
    private int _prevProjectileCount;

    public PlayerStance CurrentStance { get; private set; } = PlayerStance.Standing;
    public bool IsCrouched => CurrentStance == PlayerStance.Crouched;
    public NoiseRing CurrentNoise { get; private set; } = NoiseRing.ForStance(PlayerStance.Standing);
    public SurfaceType CurrentSurface { get; private set; } = SurfaceType.Grass;
    public FootstepProfile CurrentFootstep => StealthModel.Footstep(CurrentSurface);
    public MusicState MusicTarget => _music.CurrentState;
    public (float Calm, float Tension, float Combat, float Horde) MusicWeights => _music.Weights;
    public (float CalmDb, float TensionDb, float CombatDb, float HordeDb) MusicGainsDb => _music.GainsDb;
    public float LiveNoiseRadiusM => _visualRadiusM;
    public int SuspiciousZombieCount { get; private set; }
    public int AlertedZombieCount { get; private set; }
    public float NearestThreatDistanceM { get; private set; } = 999f;
    public int RoutedFootstepCount { get; private set; }
    public SurfaceType LastRoutedSurface { get; private set; } = SurfaceType.Grass;
    public GodotStealthRingAndPipsRenderer Renderer => _renderer;
    public GodotAdaptiveMusicCrossfader MusicCrossfader => _music;
    public GodotStealthHudPill HudPill => _hudPill;

    public void Initialize(ZomberaMain host)
    {
        _host = host;
        if (host == null) return;
        _renderer.Initialize(host);
        _music.Initialize(host);
        _hudPill.Initialize(host);
    }

    public void Dispose()
    {
        _hudPill.Dispose();
        _music.Dispose();
        _renderer.Dispose();
        _perceptions.Clear();
        _activePips.Clear();
    }

    // [C] toggles crouch/sneak <-> standing: Lv 1..100 speed scaling (0.42x..1.00x), 3x quieter ring, 0.6x zombie sight.
    public void ToggleCrouch()
    {
        CurrentStance = CurrentStance == PlayerStance.Crouched ? PlayerStance.Standing : PlayerStance.Crouched;
        CurrentNoise = NoiseRing.ForStance(CurrentStance);
    }

    public void SetStance(PlayerStance stance)
    {
        CurrentStance = stance;
        CurrentNoise = NoiseRing.ForStance(stance);
    }

    public float GetStealthMoveSpeedMultiplier(int stealthSkillLevel)
    {
        if (CurrentStance != PlayerStance.Crouched) return 1.0f;
        var t = Math.Clamp((stealthSkillLevel - 1f) / 99f, 0f, 1f);
        return 0.42f + 0.58f * t;
    }

    public float GetStealthCrouchPelvisDropM() => IsCrouched ? 0.34f : 0f;

    public string GetPreferredStealthClipHint(bool isMoving) =>
        IsCrouched ? (isMoving ? "Crouch_Fwd" : "Crouch_Idle") : string.Empty;

    public static string FindCrouchAnimClip(AnimationPlayer ap, bool moving)
    {
        if (ap == null) return null;
        var names = ap.GetAnimationList();
        var kw = moving ? "walk" : "idle";
        string fallback = null;
        for (var i = 0; i < names.Length; i++)
        {
            var n = names[i];
            if (n.IndexOf("crouch", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("sneak", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (n.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 || (moving && n.IndexOf("fwd", StringComparison.OrdinalIgnoreCase) >= 0)) return n;
            fallback ??= n;
        }
        return fallback;
    }

    public void EmitNoisePulse(float radiusM, bool isGunshot = false)
    {
        _pulseRadiusM = MathF.Max(_pulseRadiusM, radiusM);
        _pulseDecayRate = isGunshot ? 18f : 11f;
        if (isGunshot) _gunshotPulseSec = MathF.Max(_gunshotPulseSec, 0.95f);
        _echoPhase01 = 0f;
    }

    public void Tick(float dt, bool isPlaying = true, bool hideHud = false)
    {
        if (dt <= 0f) return;
        _clockSec += dt;

        var playerPos = ResolvePlayerPos(out var playerSpeed, out var playerMoving);
        SyncDynamicStanceAndGunshots(playerSpeed);
        CurrentSurface = SampleSurfaceAt(playerPos);

        // Acoustic footstep cadence + 6-surface G47 GodotAudioBridge routing
        TickFootsteps(dt, playerPos, playerSpeed, playerMoving);

        // Live noise radius with smooth lerp + pulse decay
        var surfMul = CurrentFootstep.NoiseMultiplier;
        var moveScale = playerMoving ? (CurrentStance == PlayerStance.Crouched ? 1.28f : 1.0f) : 0.72f;
        var baseRadius = StealthModel.NoiseRadius(CurrentStance) * surfMul * moveScale;
        _pulseRadiusM = MathF.Max(0f, _pulseRadiusM - _pulseDecayRate * dt);
        _gunshotPulseSec = MathF.Max(0f, _gunshotPulseSec - dt);
        var targetRadius = MathF.Max(baseRadius, _pulseRadiusM);
        _visualRadiusM = Mathf.Lerp(_visualRadiusM, targetRadius, Math.Clamp(dt * 9.5f, 0f, 1f));
        CurrentNoise = new NoiseRing(_visualRadiusM, StealthModel.DecayRate(CurrentStance));
        _echoPhase01 = (_echoPhase01 + dt * (_gunshotPulseSec > 0f ? 1.85f : 1.05f)) % 1.0f;

        // Live zombie FOV + hearing awareness & '?'/'!' overhead pips
        UpdateZombieAwareness(playerPos, dt);
        var camYaw = _host?.CameraController?.YawRad ?? 0f;
        var allowVisuals = isPlaying && !hideHud;
        var showRing = allowVisuals && CurrentStance == PlayerStance.Crouched;
        _renderer.SyncNoiseRing(playerPos, _visualRadiusM, showRing, _gunshotPulseSec > 0f, _echoPhase01, _clockSec);
        _renderer.SyncAwarenessPips(_activePips, allowVisuals, camYaw, _clockSec);

        // Adaptive 4-layer dB music crossfader
        var heat = Math.Clamp(_host?.OutbreakHeatmap?.GetHeatmapSnapshot().PeakHeat ?? 0f, 0f, 1f);
        var targetMusic = StealthModel.SelectMusic(AlertedZombieCount, NearestThreatDistanceM, heat, SuspiciousZombieCount);
        _music.Step(targetMusic, dt, allowPlayback: isPlaying);

        // Compact Crimson Stealth HUD pill (visible only when crouched/alerted/pulsing; hidden in QA/menu)
        _hudPill.Update(
            CurrentStance, _visualRadiusM, CurrentSurface,
            SuspiciousZombieCount, AlertedZombieCount, _music.CurrentState,
            isPlaying, hideHud, _gunshotPulseSec > 0f);
    }

    public SurfaceType SampleSurfaceAt(Vector3 pos)
    {
        bool water = pos.Y < -0.2f;
        if (water) return SurfaceType.Water;

        bool metal = IsNearMetalStructure(pos);
        if (metal) return SurfaceType.Metal;

        bool interior = IsInsideBuildingFootprint(pos);
        if (interior) return SurfaceType.Wood;

        bool onRoad = false, dirt = false;
        var scene = _host?.WorldScene;
        if (scene != null)
        {
            var near = scene.QueryPolylinesNear(pos.X, pos.Z, 4.2f);
            if (near != null && near.Count > 0) { onRoad = true; dirt = near[0].isDirtTrack; }
        }
        return StealthModel.ClassifySurface(interior: false, water: false, onRoad, dirt, metalSurface: false);
    }

    public bool RouteFootstep(Vector3 worldPos, SurfaceType? surfaceOverride = null)
    {
        var surf = surfaceOverride ?? CurrentSurface;
        var prof = StealthModel.Footstep(surf);
        var pitch = Math.Clamp(prof.SpatialPitchScale + (CurrentStance == PlayerStance.Sprinting ? 0.08f : CurrentStance == PlayerStance.Crouched ? -0.07f : 0f), 0.55f, 1.45f);
        var routed = false;

        var audio = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge;
        if (audio != null)
            routed |= audio.PlaySpatialCue("footstep", worldPos, pitch);

        var lib = _host?.SoundLibrary;
        if (lib?.Catalog != null)
        {
            var clips = lib.Catalog.Clips(prof.SoundBank);
            if (clips != null && clips.Count > 0)
            {
                var volDb = CurrentStance == PlayerStance.Crouched ? -10f : CurrentStance == PlayerStance.Sprinting ? 1.5f : -3.5f;
                lib.PlaySfx(prof.SoundBank, worldPos, volDb);
                routed = true;
            }
        }

        LastRoutedSurface = surf;
        RoutedFootstepCount++;
        if (prof.NoiseMultiplier >= 1.2f || CurrentStance == PlayerStance.Sprinting)
            EmitNoisePulse(StealthModel.NoiseRadius(CurrentStance) * prof.NoiseMultiplier, isGunshot: false);
        return routed;
    }

    public StealthAudioSelfTestResult RunSelfTest() => RunHeadlessSelfTest();

    public StealthAudioSelfTestResult RunHeadlessSelfTest()
    {
        // 1) Crouch noise reduction + 3D ring visibility gating (crouched=shown, standing/QA=hidden, shadowless)
        float cr = StealthModel.NoiseRadius(PlayerStance.Crouched);
        float wk = StealthModel.NoiseRadius(PlayerStance.Standing);
        float sp = StealthModel.NoiseRadius(PlayerStance.Sprinting);
        bool crouchNoiseOk = cr < wk && wk < sp
            && Mathf.IsEqualApprox(cr, 2.5f) && Mathf.IsEqualApprox(wk, 7.5f) && Mathf.IsEqualApprox(sp, 18f);

        SetStance(PlayerStance.Crouched);
        var crouchLv1Speed = GetStealthMoveSpeedMultiplier(1);
        var crouchLv50Speed = GetStealthMoveSpeedMultiplier(50);
        var crouchLv100Speed = GetStealthMoveSpeedMultiplier(100);
        var crouchApiOk = IsCrouched
            && crouchLv1Speed < 0.50f && crouchLv1Speed >= 0.40f
            && crouchLv50Speed > crouchLv1Speed && crouchLv50Speed < crouchLv100Speed
            && crouchLv100Speed >= 0.99f
            && GetStealthCrouchPelvisDropM() >= 0.33f
            && GetPreferredStealthClipHint(isMoving: true) == "Crouch_Fwd"
            && GetPreferredStealthClipHint(isMoving: false) == "Crouch_Idle";
        EmitNoisePulse(14f, isGunshot: true);
        _renderer.SyncNoiseRing(Vector3.Zero, 14f, showRing: true, gunshotPulse: true, echoPhase01: 0.4f, clockSec: 1f);
        bool ringShown = _host == null || (_renderer.IsRingVisible && _renderer.RingVisibleInstances >= 48 && _renderer.AllShadowless);
        _renderer.SyncNoiseRing(Vector3.Zero, 7.5f, showRing: false, gunshotPulse: false, echoPhase01: 0f, clockSec: 1f);
        bool ringHidden = _host == null || (!_renderer.IsRingVisible && _renderer.RingVisibleInstances == 0);
        crouchNoiseOk &= crouchApiOk && ringShown && ringHidden;

        // 2) Vision cone + hearing + '?'/'!' suspicion pip transitions & 1-draw MultiMesh emission
        var z = new ZombiePerception();
        bool seesFront = z.CanSee(Vector3.Zero, Vector3.Forward, new Vector3(0, 0, -5), 1f);
        bool missesBack = !z.CanSee(Vector3.Zero, Vector3.Forward, new Vector3(0, 0, 5), 1f);
        bool missesSide = !z.CanSee(Vector3.Zero, Vector3.Forward, new Vector3(10, 0, 0), 1f);
        bool crouchHides = !z.CanSee(Vector3.Zero, Vector3.Forward, new Vector3(0, 0, -12), StealthModel.DetectionRangeMul(PlayerStance.Crouched));
        bool hearsWalk = z.CanHear(Vector3.Zero, new Vector3(0, 0, 5), wk);
        bool missesCrouch = !z.CanHear(Vector3.Zero, new Vector3(0, 0, 5), cr);
        var stSusp = z.StepAwareness(seen: false, heard: true, chasingHint: false, dt: 0.5f);
        var stAlert = z.StepAwareness(seen: true, heard: true, chasingHint: false, dt: 0.8f);
        var testPips = new[]
        {
            new AlertedZombiePip(1, new Vector3(4, 0, 0), AlertState.Suspicious, 0.45f),
            new AlertedZombiePip(2, new Vector3(-4, 0, 0), AlertState.Alerted, 0.95f)
        };
        _renderer.SyncAwarenessPips(testPips, showPips: true, camYawRad: 0f, clockSec: 1f);
        bool pipsOk = stSusp == AlertState.Suspicious && stAlert == AlertState.Alerted
            && (_host == null || (_renderer.PipVisibleInstances >= 6 && _renderer.AllShadowless));
        _renderer.SyncAwarenessPips(Array.Empty<AlertedZombiePip>(), showPips: false, camYawRad: 0f, clockSec: 1f);
        bool visionConeOk = seesFront && missesBack && missesSide && crouchHides && hearsWalk && missesCrouch && pipsOk;

        // 3) All 6 distinct surfaces (Asphalt, Grass, Dirt, Wood, Metal, Water) classified & routed via GodotAudioBridge
        var surfaces = new HashSet<SurfaceType>
        {
            StealthModel.ClassifySurface(false, false, true, false, false),  // Asphalt
            StealthModel.ClassifySurface(false, false, false, false, false), // Grass
            StealthModel.ClassifySurface(false, false, true, true, false),   // Dirt
            StealthModel.ClassifySurface(true, false, false, false, false),  // Wood
            StealthModel.ClassifySurface(false, false, false, false, true),  // Metal
            StealthModel.ClassifySurface(false, true, false, false, false),  // Water
        };
        int stepsBefore = RoutedFootstepCount;
        foreach (var s in surfaces) RouteFootstep(Vector3.Zero, s);
        bool footstepRouteOk = surfaces.Count == StealthModel.SurfaceCount && RoutedFootstepCount == stepsBefore + StealthModel.SurfaceCount;

        // 4) Adaptive music dB crossfade Calm -> Tension -> Combat -> Horde + compact HUD pill gating
        bool musicLadder =
            StealthModel.SelectMusic(0, 999f, 0f) == MusicState.Calm &&
            StealthModel.SelectMusic(0, 999f, 0.4f) == MusicState.Tension &&
            StealthModel.SelectMusic(2, 8f, 0.4f) == MusicState.Combat &&
            StealthModel.SelectMusic(7, 5f, 0.9f) == MusicState.Horde;
        var xf = new GodotAdaptiveMusicCrossfader();
        xf.Step(MusicState.Tension, 1.0f, allowPlayback: false, immediateHoldBypass: true);
        xf.Step(MusicState.Combat, 1.0f, allowPlayback: false, immediateHoldBypass: true);
        xf.Step(MusicState.Horde, 1.5f, allowPlayback: false, immediateHoldBypass: true);
        bool dbCrossfadeOk = xf.CurrentState == MusicState.Horde && xf.GainsDb.HordeDb > -14f && xf.GainsDb.CalmDb < -28f;

        _hudPill.Update(PlayerStance.Crouched, 2.5f, SurfaceType.Grass, 1, 0, MusicState.Tension, isPlaying: true, hideHud: false, activePulse: false);
        bool pillShown = _host == null || _hudPill.IsVisible;
        _hudPill.Update(PlayerStance.Standing, 7.5f, SurfaceType.Asphalt, 0, 0, MusicState.Calm, isPlaying: true, hideHud: true, activePulse: false);
        bool pillHiddenQa = _host == null || !_hudPill.IsVisible;
        bool musicStatesOk = musicLadder && dbCrossfadeOk && pillShown && pillHiddenQa;

        // Clean state reset after self-test + verify standing crouch reset
        SetStance(PlayerStance.Standing);
        crouchNoiseOk &= !IsCrouched
            && Mathf.IsEqualApprox(GetStealthMoveSpeedMultiplier(1), 1.0f)
            && Mathf.IsEqualApprox(GetStealthCrouchPelvisDropM(), 0f)
            && GetPreferredStealthClipHint(isMoving: true).Length == 0;
        _pulseRadiusM = 0f;
        _gunshotPulseSec = 0f;
        _music.ResetToCalm();

        bool ok = crouchNoiseOk && visionConeOk && footstepRouteOk && musicStatesOk;
        return new StealthAudioSelfTestResult(ok, crouchNoiseOk, visionConeOk, surfaces.Count, musicStatesOk);
    }

    private void SyncDynamicStanceAndGunshots(float playerSpeed)
    {
        if (CurrentStance != PlayerStance.Crouched)
            CurrentStance = playerSpeed >= 5.2f ? PlayerStance.Sprinting : PlayerStance.Standing;

        var projCount = _host?.Ballistics?.ActiveProjectileCount ?? 0;
        if (projCount > _prevProjectileCount) EmitNoisePulse(20f, isGunshot: true);
        _prevProjectileCount = projCount;
    }

    private void TickFootsteps(float dt, Vector3 playerPos, float playerSpeed, bool playerMoving)
    {
        if (!playerMoving || playerSpeed < 0.35f) { _footstepAccumSec = 0f; return; }
        var stepInterval = 1f / MathF.Max(0.8f, CurrentFootstep.CadenceHz * StealthModel.StanceSpeedMul(CurrentStance));
        _footstepAccumSec += dt;
        if (_footstepAccumSec < stepInterval) return;
        _footstepAccumSec = 0f;
        RouteFootstep(playerPos, CurrentSurface);
    }

    private void UpdateZombieAwareness(Vector3 playerPos, float dt)
    {
        _activePips.Clear();
        SuspiciousZombieCount = 0;
        AlertedZombieCount = 0;
        NearestThreatDistanceM = 999f;

        var zombies = _host?.LastFrame?.Zombies;
        if (zombies == null || zombies.Count == 0) return;

        var sightMul = StealthModel.DetectionRangeMul(CurrentStance);
        var maxSq = ZombieScanRangeM * ZombieScanRangeM;
        var terrain = _host?.WorldScene?.Terrain;

        for (var i = 0; i < zombies.Count; i++)
        {
            var z = zombies[i];
            var dx = z.X - playerPos.X;
            var dz = z.Z - playerPos.Z;
            var dSq = dx * dx + dz * dz;
            if (dSq > maxSq) continue;

            if (!_perceptions.TryGetValue(z.Id, out var sensor))
            {
                if (_perceptions.Count >= MaxTrackedZombies) continue;
                sensor = new ZombiePerception();
                _perceptions[z.Id] = sensor;
            }

            var zy = terrain != null ? terrain.Sample(z.X, z.Z) : z.Y;
            var zPos = new Vector3(z.X, zy, z.Z);
            var facing = new Vector3(MathF.Sin(-z.Yaw), 0f, MathF.Cos(-z.Yaw));
            var seen = sensor.CanSee(zPos, facing, playerPos, sightMul);
            var heard = sensor.CanHear(zPos, playerPos, _visualRadiusM);
            var chasing = string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase);
            var st = sensor.StepAwareness(seen, heard, chasing, dt);
            if (st == AlertState.Unaware) continue;

            var dist = MathF.Sqrt(dSq);
            if (dist < NearestThreatDistanceM) NearestThreatDistanceM = dist;
            if (st == AlertState.Alerted) AlertedZombieCount++; else SuspiciousZombieCount++;
            _activePips.Add(new AlertedZombiePip(z.Id, zPos, st, sensor.Suspicion));
        }

        PruneStalePerceptions();
    }

    private void PruneStalePerceptions()
    {
        if (_perceptions.Count <= MaxTrackedZombies - 4) return;
        _staleIds.Clear();
        foreach (var kv in _perceptions)
            if (kv.Value.State == AlertState.Unaware && kv.Value.Suspicion <= 0.01f) _staleIds.Add(kv.Key);
        for (var i = 0; i < _staleIds.Count; i++) _perceptions.Remove(_staleIds[i]);
    }

    private Vector3 ResolvePlayerPos(out float speed, out bool moving)
    {
        var p = _host?.LastFrame?.Player;
        speed = p?.Speed ?? 0f;
        moving = p?.Moving == true;
        var x = p?.X ?? _host?.CameraController?.TargetXZ.X ?? 0f;
        var z = p?.Z ?? _host?.CameraController?.TargetXZ.Y ?? 0f;
        var y = _host?.WorldScene?.Terrain != null ? _host.WorldScene.Terrain.Sample(x, z) : (p?.Y ?? 0f);
        return new Vector3(x, y, z);
    }

    private bool IsNearMetalStructure(Vector3 pos)
    {
        var outposts = _host?.FactionsWanted?.Outposts;
        if (outposts != null)
        {
            for (var i = 0; i < outposts.Count; i++)
            {
                var c = outposts[i].CenterXZ;
                var dx = pos.X - (c.X - 6.5f);
                var dz = pos.Z - (c.Y - 5.2f);
                if (dx * dx + dz * dz <= 18f) return true; // military hangar/fuel tank metal pad
            }
        }
        return false;
    }

    private bool IsInsideBuildingFootprint(Vector3 pos)
    {
        var buildings = _host?.WorldScene?.Buildings;
        if (buildings == null) return false;
        for (var i = 0; i < buildings.Count; i++)
        {
            var b = buildings[i];
            var hw = MathF.Max(2.5f, b.Width * 0.5f);
            var hd = MathF.Max(2.5f, b.Depth * 0.5f);
            if (MathF.Abs(b.X - pos.X) <= hw && MathF.Abs(b.Z - pos.Z) <= hd) return true;
        }
        return false;
    }
}
