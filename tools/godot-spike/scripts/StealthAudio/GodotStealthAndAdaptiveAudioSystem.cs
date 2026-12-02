// GodotStealthAndAdaptiveAudioSystem.cs — Milestone G39 / L17:
// Surface-calibrated acoustic noise radius, instant Spotted-vs-Hidden visual pulse,
// zombie FOV/hearing '?'/'!' awareness pips, 6-surface footstep routing, smooth volume-dB
// adaptive music crossfader, and non-overlapping Crimson Stealth HUD pill.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike;

public sealed record StealthAudioSelfTestResult(
    bool Ok, bool CrouchNoiseOk, bool VisionConeOk, int Surfaces, bool MusicStatesOk, bool StealthRadiusOk = true)
{
    public string FormatSmokeLine() =>
        $"[StealthAudio] SelfTest={(Ok ? "PASS" : "FAIL")} CrouchNoiseOk={CrouchNoiseOk} " +
        $"StealthRadiusOk={StealthRadiusOk} VisionConeOk={VisionConeOk} Surfaces={Surfaces} MusicStatesOk={MusicStatesOk}";
}

public sealed partial class GodotStealthAndAdaptiveAudioSystem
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
    private AlertState _prevAggregateAlert = AlertState.Unaware;
    private StealthTransitionKind _transitionKind = StealthTransitionKind.None;
    private float _transitionPulseSec;
    private float _transitionDurationSec = 0.55f;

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
    public StealthTransitionKind LastTransitionKind => _transitionKind;
    public float TransitionPulse01 =>
        _transitionDurationSec > 0.001f ? Math.Clamp(_transitionPulseSec / _transitionDurationSec, 0f, 1f) : 0f;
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
        var enteringCrouch = CurrentStance != PlayerStance.Crouched;
        CurrentStance = enteringCrouch ? PlayerStance.Crouched : PlayerStance.Standing;
        if (_host != null) CurrentSurface = SampleSurfaceAt(ResolvePlayerPos(out _, out _));
        CurrentNoise = new NoiseRing(
            StealthModel.ComputeEffectiveNoiseRadius(CurrentStance, CurrentSurface, isMoving: false),
            StealthModel.DecayRate(CurrentStance));
        if (enteringCrouch && AlertedZombieCount == 0 && SuspiciousZombieCount == 0)
            TriggerStealthTransition(StealthTransitionKind.Hidden);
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
        var effectiveRadius = isGunshot ? MathF.Max(radiusM, StealthModel.GunshotNoiseRadiusM) : radiusM;
        _pulseRadiusM = MathF.Max(_pulseRadiusM, effectiveRadius);
        _pulseDecayRate = isGunshot ? 20f : 11f;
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

        // Surface-calibrated noise radius with smooth lerp + pulse decay
        _pulseRadiusM = MathF.Max(0f, _pulseRadiusM - _pulseDecayRate * dt);
        _gunshotPulseSec = MathF.Max(0f, _gunshotPulseSec - dt);
        var targetRadius = StealthModel.ComputeEffectiveNoiseRadius(
            CurrentStance, CurrentSurface, playerMoving, isGunshot: _gunshotPulseSec > 0f, activePulseM: _pulseRadiusM);
        _visualRadiusM = Mathf.Lerp(_visualRadiusM, targetRadius, Math.Clamp(dt * 9.5f, 0f, 1f));
        CurrentNoise = new NoiseRing(_visualRadiusM, StealthModel.DecayRate(CurrentStance));
        _echoPhase01 = (_echoPhase01 + dt * (_gunshotPulseSec > 0f ? 1.85f : 1.05f)) % 1.0f;

        // Live zombie FOV + hearing awareness & instant Spotted vs Hidden visual pulse
        UpdateZombieAwareness(playerPos, dt);
        StepTransitionPulse(dt);

        var suppressHud = hideHud || (_host?.IsQaHudHidden == true) || (_host?.IsHudVisible == false) || ShouldSuppressStealthHud();
        var camYaw = _host?.CameraController?.YawRad ?? 0f;
        var allowVisuals = isPlaying && !suppressHud;
        var pulse01 = TransitionPulse01;
        var showRing = allowVisuals && (CurrentStance == PlayerStance.Crouched || pulse01 > 0.10f);
        _renderer.SyncNoiseRing(playerPos, _visualRadiusM, showRing, _gunshotPulseSec > 0f, _echoPhase01, _clockSec, _transitionKind, pulse01);
        _renderer.SyncAwarenessPips(_activePips, allowVisuals, camYaw, _clockSec);

        // Adaptive 4-layer dB music crossfader
        var heat = Math.Clamp(_host?.OutbreakHeatmap?.GetHeatmapSnapshot().PeakHeat ?? 0f, 0f, 1f);
        var targetMusic = StealthModel.SelectMusic(AlertedZombieCount, NearestThreatDistanceM, heat, SuspiciousZombieCount);
        _music.Step(targetMusic, dt, allowPlayback: isPlaying);

        // Compact Crimson Stealth HUD pill (below top compass, zero HUD overlap)
        _hudPill.Update(
            CurrentStance, _visualRadiusM, CurrentSurface,
            SuspiciousZombieCount, AlertedZombieCount, _music.CurrentState,
            isPlaying, suppressHud, _gunshotPulseSec > 0f, dt, _transitionKind, pulse01);
    }

    public SurfaceType SampleSurfaceAt(Vector3 pos) => SampleSurfaceAt(_host?.WorldScene, pos, IsNearMetalStructure(pos), IsInsideBuildingFootprint(pos));

    public static SurfaceType SampleSurfaceAt(LoadedWorldSimScene scene, Vector3 pos, bool metalSurface = false, bool interior = false)
    {
        if (pos.Y < -0.2f) return SurfaceType.Water;
        if (metalSurface) return SurfaceType.Metal;
        if (interior) return SurfaceType.Wood;
        var onRoad = TrySampleRoadDeckExact(scene, pos.X, pos.Z, out var dirt);
        return StealthModel.ClassifySurface(interior: false, water: false, onRoad, dirt, metalSurface: false);
    }

    // Exact point-to-polyline road deck check (zero-alloc via RoadGrid 3x3 cells) so open residential yards outside road curbs resolve to GRASS.
    private static bool TrySampleRoadDeckExact(LoadedWorldSimScene scene, float x, float z, out bool isDirtTrack)
    {
        isDirtTrack = false;
        if (scene?.Polylines == null || scene.Polylines.Count == 0) return false;
        var bestDistSq = float.MaxValue;
        var found = false;

        if (scene.RoadGrid != null && scene.RoadGrid.Count > 0)
        {
            var gx = (int)MathF.Floor(x / LoadedWorldSimScene.RoadCellSize);
            var gz = (int)MathF.Floor(z / LoadedWorldSimScene.RoadCellSize);
            for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var key = ((long)(gx + dx) << 32) | (uint)(gz + dz);
                    if (!scene.RoadGrid.TryGetValue(key, out var bucket) || bucket == null) continue;
                    EvaluatePolylineIndices(scene.Polylines, bucket, x, z, ref bestDistSq, ref isDirtTrack, ref found);
                }
            return found;
        }

        var near = scene.QueryPolylinesNear(x, z, 12f);
        if (near == null || near.Count == 0) return false;
        for (var i = 0; i < near.Count; i++)
            EvaluatePolyline(near[i], x, z, ref bestDistSq, ref isDirtTrack, ref found);
        return found;
    }

    private static void EvaluatePolylineIndices(
        IReadOnlyList<RoadPolyline> polylines, List<int> indices, float x, float z,
        ref float bestDistSq, ref bool isDirtTrack, ref bool found)
    {
        for (var i = 0; i < indices.Count; i++)
        {
            var idx = indices[i];
            if (idx >= 0 && idx < polylines.Count)
                EvaluatePolyline(polylines[idx], x, z, ref bestDistSq, ref isDirtTrack, ref found);
        }
    }

    private static void EvaluatePolyline(
        RoadPolyline poly, float x, float z, ref float bestDistSq, ref bool isDirtTrack, ref bool found)
    {
        var halfW = MathF.Max(2.2f, poly.widthMeters * 0.5f);
        var limitSq = halfW * halfW;
        var dSq = PointToPolylineDistSq(poly, x, z);
        if (dSq > limitSq || dSq >= bestDistSq) return;
        bestDistSq = dSq;
        isDirtTrack = poly.isDirtTrack;
        found = true;
    }

    private static float PointToPolylineDistSq(RoadPolyline poly, float x, float z)
    {
        var pts = poly?.pointsXZ;
        if (pts == null || pts.Count == 0) return float.MaxValue;
        var best = float.MaxValue;
        for (var i = 0; i + 1 < pts.Count; i++)
        {
            var ax = pts[i].x; var az = pts[i].y;
            var dx = pts[i + 1].x - ax; var dz = pts[i + 1].y - az;
            var lenSq = dx * dx + dz * dz;
            var t = lenSq > 1e-4f ? Math.Clamp(((x - ax) * dx + (z - az) * dz) / lenSq, 0f, 1f) : 0f;
            var px = ax + dx * t - x; var pz = az + dz * t - z;
            var dSq = px * px + pz * pz;
            if (dSq < best) best = dSq;
        }
        return best;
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
            EmitNoisePulse(StealthModel.ComputeEffectiveNoiseRadius(CurrentStance, surf, isMoving: true), isGunshot: false);
        return routed;
    }

    public StealthAudioSelfTestResult RunSelfTest() => RunHeadlessSelfTest();

    private void TriggerStealthTransition(StealthTransitionKind kind)
    {
        _transitionKind = kind;
        _transitionDurationSec = kind == StealthTransitionKind.Spotted ? 0.65f : 0.55f;
        _transitionPulseSec = _transitionDurationSec;
        _hudPill.TriggerTransitionPulse(kind);
    }

    private void StepTransitionPulse(float dt)
    {
        var cur = AlertedZombieCount > 0 ? AlertState.Alerted
            : SuspiciousZombieCount > 0 ? AlertState.Suspicious
            : AlertState.Unaware;

        if (cur == AlertState.Alerted && _prevAggregateAlert != AlertState.Alerted)
            TriggerStealthTransition(StealthTransitionKind.Spotted);
        else if (cur == AlertState.Unaware && _prevAggregateAlert != AlertState.Unaware)
            TriggerStealthTransition(StealthTransitionKind.Hidden);
        else if (cur == AlertState.Suspicious && _prevAggregateAlert == AlertState.Unaware)
            TriggerStealthTransition(StealthTransitionKind.Caution);
        else if (_transitionPulseSec > 0f)
            _transitionPulseSec = MathF.Max(0f, _transitionPulseSec - dt);

        _prevAggregateAlert = cur;
    }

    private bool ShouldSuppressStealthHud()
    {
        if (_host?.Subsystems?.GameplaySystem is not GodotPlaytestController pt) return false;
        return pt.IsMenuActive || pt.IsBuildModeActive || pt.DriveController?.IsActive == true
            || pt.CrimsonUi?.ActivePanelIndex >= 0 || pt.DiagHelp?.IsControlsOpen == true || pt.RedPen?.IsOpen == true;
    }

    private void SyncDynamicStanceAndGunshots(float playerSpeed)
    {
        if (CurrentStance != PlayerStance.Crouched)
            CurrentStance = playerSpeed >= 5.2f ? PlayerStance.Sprinting : PlayerStance.Standing;

        var projCount = _host?.Ballistics?.ActiveProjectileCount ?? 0;
        if (projCount > _prevProjectileCount) EmitNoisePulse(StealthModel.GunshotNoiseRadiusM, isGunshot: true);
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
        if (outposts == null) return false;
        for (var i = 0; i < outposts.Count; i++)
        {
            var c = outposts[i].CenterXZ;
            var dx = pos.X - (c.X - 6.5f);
            var dz = pos.Z - (c.Y - 5.2f);
            if (dx * dx + dz * dz <= 18f) return true;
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
