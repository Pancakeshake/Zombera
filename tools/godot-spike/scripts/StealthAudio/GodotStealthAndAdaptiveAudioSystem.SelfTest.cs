// GodotStealthAndAdaptiveAudioSystem.SelfTest.cs — Headless verification for G39 / L17:
// stance & surface-calibrated acoustic noise radii (grass/crouch < asphalt sprint < gunshot),
// instant Spotted-vs-Hidden visual pulse, non-overlapping HUD pill bounds, zombie FOV/hearing,
// 6-surface footstep routing, and 4-layer dB adaptive music crossfade.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotStealthAndAdaptiveAudioSystem
{
    public StealthAudioSelfTestResult RunHeadlessSelfTest()
    {
        var crouchNoiseOk = VerifyCrouchAndRing();
        var stealthRadiusOk = VerifySurfaceNoiseAndTransitionPulses();
        var visionConeOk = VerifyVisionHearingAndPips();
        var (surfacesCount, footstepRouteOk) = VerifySixSurfacesRouting();
        var musicStatesOk = VerifyMusicAndHudPillGating();

        // Clean state reset after self-test + verify standing crouch reset
        SetStance(PlayerStance.Standing);
        crouchNoiseOk &= !IsCrouched
            && Mathf.IsEqualApprox(GetStealthMoveSpeedMultiplier(1), 1.0f)
            && Mathf.IsEqualApprox(GetStealthCrouchPelvisDropM(), 0f)
            && GetPreferredStealthClipHint(isMoving: true).Length == 0;
        _pulseRadiusM = 0f;
        _gunshotPulseSec = 0f;
        _transitionKind = StealthTransitionKind.None;
        _transitionPulseSec = 0f;
        _prevAggregateAlert = AlertState.Unaware;
        _hudPill.ResetPulseState();
        _music.ResetToCalm();

        var ok = crouchNoiseOk && stealthRadiusOk && visionConeOk && footstepRouteOk && musicStatesOk;
        return new StealthAudioSelfTestResult(ok, crouchNoiseOk, visionConeOk, surfacesCount, musicStatesOk, stealthRadiusOk);
    }

    private bool VerifyCrouchAndRing()
    {
        float cr = StealthModel.NoiseRadius(PlayerStance.Crouched);
        float wk = StealthModel.NoiseRadius(PlayerStance.Standing);
        float sp = StealthModel.NoiseRadius(PlayerStance.Sprinting);
        bool crouchNoiseOk = cr < wk && wk < sp
            && Mathf.IsEqualApprox(cr, 2.5f) && Mathf.IsEqualApprox(wk, 7.5f) && Mathf.IsEqualApprox(sp, 18f);

        SetStance(PlayerStance.Crouched);
        var lv1 = GetStealthMoveSpeedMultiplier(1);
        var lv50 = GetStealthMoveSpeedMultiplier(50);
        var lv100 = GetStealthMoveSpeedMultiplier(100);
        var crouchApiOk = IsCrouched
            && lv1 < 0.50f && lv1 >= 0.40f
            && lv50 > lv1 && lv50 < lv100 && lv100 >= 0.99f
            && GetStealthCrouchPelvisDropM() >= 0.33f
            && GetPreferredStealthClipHint(isMoving: true) == "Crouch_Fwd"
            && GetPreferredStealthClipHint(isMoving: false) == "Crouch_Idle";

        EmitNoisePulse(14f, isGunshot: true);
        _renderer.SyncNoiseRing(Vector3.Zero, 14f, showRing: true, gunshotPulse: true, echoPhase01: 0.4f, clockSec: 1f, StealthTransitionKind.Spotted, 0.85f);
        bool ringShown = _host == null || (_renderer.IsRingVisible && _renderer.RingVisibleInstances >= 48 && _renderer.AllShadowless);
        _renderer.SyncNoiseRing(Vector3.Zero, 7.5f, showRing: false, gunshotPulse: false, echoPhase01: 0f, clockSec: 1f);
        bool ringHidden = _host == null || (!_renderer.IsRingVisible && _renderer.RingVisibleInstances == 0);
        return crouchNoiseOk && crouchApiOk && ringShown && ringHidden;
    }

    private bool VerifySurfaceNoiseAndTransitionPulses()
    {
        var crouchGrass = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Crouched, SurfaceType.Grass, isMoving: true);
        var crouchAsphalt = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Crouched, SurfaceType.Asphalt, isMoving: true);
        var walkGrass = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Standing, SurfaceType.Grass, isMoving: true);
        var walkAsphalt = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Standing, SurfaceType.Asphalt, isMoving: true);
        var sprintGrass = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Sprinting, SurfaceType.Grass, isMoving: true);
        var sprintAsphalt = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Sprinting, SurfaceType.Asphalt, isMoving: true);
        var sprintMetal = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Sprinting, SurfaceType.Metal, isMoving: true);
        var gunshot = StealthModel.ComputeEffectiveNoiseRadius(PlayerStance.Standing, SurfaceType.Asphalt, isMoving: false, isGunshot: true);

        var radiiOrdered = crouchGrass < 2.3f
            && crouchGrass < crouchAsphalt
            && crouchAsphalt < walkGrass
            && walkGrass < walkAsphalt
            && walkAsphalt < sprintGrass
            && sprintGrass < sprintAsphalt
            && sprintAsphalt < sprintMetal
            && sprintMetal < gunshot
            && gunshot >= StealthModel.GunshotNoiseRadiusM - 0.01f;

        var sensor = new ZombiePerception();
        var hearsSprint = sensor.CanHear(Vector3.Zero, new Vector3(0, 0, 16f), sprintAsphalt);
        var hearsGunshot = sensor.CanHear(Vector3.Zero, new Vector3(0, 0, 30f), gunshot);
        var missesCrouchGrass = !sensor.CanHear(Vector3.Zero, new Vector3(0, 0, 3.5f), crouchGrass);

        // Verify instant Spotted vs Hidden visual pulses & HUD pill clearance
        _hudPill.ResetPulseState();
        _hudPill.Update(PlayerStance.Crouched, crouchGrass, SurfaceType.Grass, 0, 1, MusicState.Combat, isPlaying: true, hideHud: false, activePulse: false, dt: 0.016f);
        var spottedPulseOk = _hudPill.LastTransitionKind == StealthTransitionKind.Spotted && _hudPill.VisualPulseIntensity01 > 0.9f;

        _hudPill.Update(PlayerStance.Crouched, crouchGrass, SurfaceType.Grass, 0, 0, MusicState.Calm, isPlaying: true, hideHud: false, activePulse: false, dt: 0.016f);
        var hiddenPulseOk = _hudPill.LastTransitionKind == StealthTransitionKind.Hidden && _hudPill.VisualPulseIntensity01 > 0.9f;

        var spottedCol = StealthModel.RingColorForTransition(StealthTransitionKind.Spotted, 0.9f, sprintAsphalt, false, 0f);
        var hiddenCol = StealthModel.RingColorForTransition(StealthTransitionKind.Hidden, 0.9f, crouchGrass, false, 0f);
        var colorDistinctOk = spottedCol.R > spottedCol.G + 0.4f && hiddenCol.G > hiddenCol.R + 0.3f;

        return radiiOrdered && hearsSprint && hearsGunshot && missesCrouchGrass
            && spottedPulseOk && hiddenPulseOk && colorDistinctOk && _hudPill.IsClearOfHudDecks;
    }

    private bool VerifyVisionHearingAndPips()
    {
        float cr = StealthModel.NoiseRadius(PlayerStance.Crouched);
        float wk = StealthModel.NoiseRadius(PlayerStance.Standing);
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
        return seesFront && missesBack && missesSide && crouchHides && hearsWalk && missesCrouch && pipsOk;
    }

    private (int Count, bool Ok) VerifySixSurfacesRouting()
    {
        var surfaces = new HashSet<SurfaceType>
        {
            StealthModel.ClassifySurface(false, false, true, false, false),
            StealthModel.ClassifySurface(false, false, false, false, false),
            StealthModel.ClassifySurface(false, false, true, true, false),
            StealthModel.ClassifySurface(true, false, false, false, false),
            StealthModel.ClassifySurface(false, false, false, false, true),
            StealthModel.ClassifySurface(false, true, false, false, false),
        };
        int stepsBefore = RoutedFootstepCount;
        foreach (var s in surfaces) RouteFootstep(Vector3.Zero, s);
        return (surfaces.Count, surfaces.Count == StealthModel.SurfaceCount && RoutedFootstepCount == stepsBefore + StealthModel.SurfaceCount);
    }

    private bool VerifyMusicAndHudPillGating()
    {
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

        _hudPill.Update(PlayerStance.Crouched, 2.0f, SurfaceType.Grass, 1, 0, MusicState.Tension, isPlaying: true, hideHud: false, activePulse: false);
        bool pillShown = _host == null || _hudPill.IsVisible;
        _hudPill.Update(PlayerStance.Standing, 7.5f, SurfaceType.Asphalt, 0, 0, MusicState.Calm, isPlaying: true, hideHud: true, activePulse: false);
        bool pillHiddenQa = _host == null || !_hudPill.IsVisible;
        return musicLadder && dbCrossfadeOk && pillShown && pillHiddenQa;
    }
}
