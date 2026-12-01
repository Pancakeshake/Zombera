// GodotStealthAudioModels.cs — Milestone G39 (Lane A15): Stealth/audio value types, 6-surface
// classifier & G47 footstep routing profiles, zombie FOV/hearing perception, and music state ladder.
using System;
using Godot;

namespace Zombera.GodotSpike;

public enum PlayerStance { Standing, Crouched, Sprinting }
public enum SurfaceType { Asphalt, Grass, Dirt, Wood, Metal, Water }
public enum AlertState { Unaware, Suspicious, Alerted }
public enum MusicState { Calm, Tension, Combat, Horde }

public static class StealthModel
{
    public const float DefaultFovDeg = 110f;
    public const int SurfaceCount = 6;

    // Acoustic noise-ring radius broadcast by the player's current stance (meters).
    public static float NoiseRadius(PlayerStance s) => s switch
    {
        PlayerStance.Crouched => 2.5f,
        PlayerStance.Sprinting => 18f,
        _ => 7.5f,
    };

    public static float StanceSpeedMul(PlayerStance s) => s switch
    {
        PlayerStance.Crouched => 0.55f,
        PlayerStance.Sprinting => 1.6f,
        _ => 1f,
    };

    // Crouch shrinks a zombie's effective sight range to 0.6x.
    public static float DetectionRangeMul(PlayerStance s) => s == PlayerStance.Crouched ? 0.6f : 1f;

    // Ring collapses at this rate (m/s) after a loud noise spike stops.
    public static float DecayRate(PlayerStance s) => s == PlayerStance.Sprinting ? 24f : 9f;

    // 6-surface classifier (Asphalt, Grass, Dirt, Wood, Metal, Water); order matters.
    public static SurfaceType ClassifySurface(bool interior, bool water, bool onRoad, bool dirtRoad, bool metalSurface)
    {
        if (water) return SurfaceType.Water;
        if (metalSurface) return SurfaceType.Metal;
        if (interior) return SurfaceType.Wood;
        if (onRoad) return dirtRoad ? SurfaceType.Dirt : SurfaceType.Asphalt;
        return SurfaceType.Grass;
    }

    // Distinct 6-surface cadence, pitch, G47 bank routing, and acoustic noise multiplier.
    public static FootstepProfile Footstep(SurfaceType t) => t switch
    {
        SurfaceType.Asphalt => new(1.90f, 180f, 0.85f, 1.04f, "Footstep.Concrete", 1.00f),
        SurfaceType.Grass => new(1.70f, 90f, 0.30f, 0.78f, "Footstep.Concrete", 0.72f),
        SurfaceType.Dirt => new(1.75f, 130f, 0.48f, 0.88f, "Footstep.Concrete", 0.86f),
        SurfaceType.Wood => new(1.82f, 155f, 0.62f, 0.96f, "Footstep.Concrete", 1.06f),
        SurfaceType.Metal => new(2.00f, 340f, 0.96f, 1.28f, "Footstep.Concrete", 1.35f),
        _ => new(1.42f, 72f, 0.22f, 0.68f, "Footstep.Water", 1.24f),
    };

    // Adaptive-music target from live zombie alerts, suspicion, threat proximity & outbreak heat.
    public static MusicState SelectMusic(int alertedCount, float nearestThreatM, float heat01, int suspiciousCount = 0)
    {
        if (alertedCount >= 6 || heat01 >= 0.75f) return MusicState.Horde;
        if (alertedCount >= 1 && nearestThreatM <= 12f) return MusicState.Combat;
        if (alertedCount >= 1 || suspiciousCount >= 1 || heat01 >= 0.30f) return MusicState.Tension;
        return MusicState.Calm;
    }

    // Acoustic ground ring color: cool cyan-slate (quiet), amber (brisk), crimson (loud/gunshot).
    public static Color RingColorForNoise(float radiusM, bool gunshotPulse, float pulsePhase)
    {
        if (gunshotPulse || radiusM > 8.5f)
        {
            var a = 0.68f + 0.22f * MathF.Abs(MathF.Sin(pulsePhase * 8.5f));
            return new Color(0.95f, 0.20f, 0.26f, a);
        }
        if (radiusM > 3.6f)
            return new Color(0.94f, 0.67f, 0.22f, 0.68f);
        return new Color(0.28f, 0.78f, 0.88f, 0.56f);
    }
}

public readonly record struct NoiseRing(float RadiusM, float DecayRate)
{
    public static NoiseRing ForStance(PlayerStance s) =>
        new(StealthModel.NoiseRadius(s), StealthModel.DecayRate(s));
}

public readonly record struct FootstepProfile(
    float CadenceHz, float PitchHz, float Sharpness,
    float SpatialPitchScale, string SoundBank, float NoiseMultiplier);

public readonly record struct AlertedZombiePip(
    int ZombieId, Vector3 WorldPos, AlertState State, float Suspicion01);

// One zombie's perception sensor: line-of-angle sight cone + hearing radius + suspicion accumulator.
public sealed class ZombiePerception
{
    public float SightRangeM = 16f;
    public float FovDeg = StealthModel.DefaultFovDeg;
    public float HearingRangeM = 10f;
    public float Suspicion;            // 0..1
    public AlertState State = AlertState.Unaware;

    public bool CanSee(Vector3 eye, Vector3 facing, Vector3 target, float rangeMul)
    {
        var to = target - eye; to.Y = 0f;
        float dist = to.Length();
        if (dist < 0.001f) return true;
        if (dist > SightRangeM * rangeMul) return false;
        var f = new Vector3(facing.X, 0f, facing.Z);
        if (f.LengthSquared() < 1e-6f) return false;
        float cos = f.Normalized().Dot(to / dist);
        return cos >= Mathf.Cos(Mathf.DegToRad(FovDeg * 0.5f));
    }

    public bool CanHear(Vector3 eye, Vector3 noiseSource, float noiseRadiusM)
    {
        var d = new Vector3(noiseSource.X - eye.X, 0f, noiseSource.Z - eye.Z).Length();
        return d <= noiseRadiusM && d <= HearingRangeM;
    }

    public AlertState StepAwareness(bool seen, bool heard, bool chasingHint, float dt)
    {
        if (chasingHint)
            Suspicion = MathF.Min(1f, MathF.Max(Suspicion + dt * 1.4f, 0.85f));
        else if (seen)
            Suspicion = MathF.Min(1f, Suspicion + dt * 0.95f);
        else if (heard)
            Suspicion = MathF.Min(0.85f, Suspicion + dt * 0.65f);
        else
            Suspicion = MathF.Max(0f, Suspicion - dt * 0.42f);

        State = Suspicion >= 0.75f ? AlertState.Alerted
            : Suspicion >= 0.18f ? AlertState.Suspicious
            : AlertState.Unaware;
        return State;
    }
}
