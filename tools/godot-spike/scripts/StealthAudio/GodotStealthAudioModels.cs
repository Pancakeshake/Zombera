// GodotStealthAudioModels.cs — Milestone G39 stealth/audio value types + pure classifiers.
// Data + headless-safe math only; the system module renders and self-tests against these.
using Godot;

namespace Zombera.GodotSpike;

public enum PlayerStance { Standing, Crouched, Sprinting }
public enum SurfaceType { Asphalt, Grass, CeramicTile, Wood, Gravel, Water }
public enum AlertState { Unaware, Suspicious, Alerted }
public enum MusicState { Calm, Tension, Combat, Horde }

public static class StealthModel
{
    public const float DefaultFovDeg = 110f;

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

    // Ring collapses at this rate (m/s) after the noise stops.
    public static float DecayRate(PlayerStance s) => s == PlayerStance.Sprinting ? 24f : 9f;

    // Surface under the player from cheap world queries; order matters (water/interior win).
    public static SurfaceType ClassifySurface(bool interior, bool water, bool onRoad, bool dirtRoad, bool hardFloor)
    {
        if (water) return SurfaceType.Water;
        if (interior) return hardFloor ? SurfaceType.CeramicTile : SurfaceType.Wood;
        if (onRoad) return dirtRoad ? SurfaceType.Gravel : SurfaceType.Asphalt;
        return SurfaceType.Grass;
    }

    // Distinct footstep cadence/pitch/sharpness per surface for procedural synthesis.
    public static FootstepProfile Footstep(SurfaceType t) => t switch
    {
        SurfaceType.Asphalt => new(1.9f, 180f, 0.85f),
        SurfaceType.Grass => new(1.7f, 90f, 0.30f),
        SurfaceType.CeramicTile => new(2.0f, 320f, 0.95f),
        SurfaceType.Wood => new(1.8f, 150f, 0.55f),
        SurfaceType.Gravel => new(1.75f, 220f, 0.70f),
        _ => new(1.4f, 70f, 0.20f), // Water: muffled splash
    };

    // Adaptive-music target from the live threat picture.
    public static MusicState SelectMusic(int alertedCount, float nearestThreatM, float heat01)
    {
        if (alertedCount >= 6 || heat01 >= 0.75f) return MusicState.Horde;
        if (alertedCount >= 1 && nearestThreatM <= 12f) return MusicState.Combat;
        if (alertedCount >= 1 || heat01 >= 0.3f) return MusicState.Tension;
        return MusicState.Calm;
    }
}

public readonly record struct NoiseRing(float RadiusM, float DecayRate)
{
    public static NoiseRing ForStance(PlayerStance s) =>
        new(StealthModel.NoiseRadius(s), StealthModel.DecayRate(s));
}

public readonly record struct FootstepProfile(float CadenceHz, float PitchHz, float Sharpness);

// One zombie's perception sensor: line-of-angle sight cone + hearing radius.
public sealed class ZombiePerception
{
    public float SightRangeM = 16f;
    public float FovDeg = StealthModel.DefaultFovDeg;
    public float HearingRangeM = 10f;
    public float Suspicion;            // 0..1
    public AlertState State = AlertState.Unaware;

    // In-cone sight test on the XZ plane. rangeMul folds in the player's crouch discount.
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

    // Heard when the player's noise ring reaches it and it is within hearing range.
    public bool CanHear(Vector3 eye, Vector3 noiseSource, float noiseRadiusM)
    {
        var d = new Vector3(noiseSource.X - eye.X, 0f, noiseSource.Z - eye.Z).Length();
        return d <= noiseRadiusM && d <= HearingRangeM;
    }
}
