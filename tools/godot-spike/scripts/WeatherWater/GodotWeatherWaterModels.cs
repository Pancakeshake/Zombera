// GodotWeatherWaterModels.cs — G40 data + pure classify/integration helpers for weather, water & boats.
// Pure so the headless self-test exercises them with synthetic depth/terrain (zero GPU).
using Godot;

namespace Zombera.GodotSpike.WeatherWater
{
    public enum ImmersionState { Dry, Wading, Swimming }
    public enum Season { Spring, Summer, Autumn, Winter }

    public sealed class PlayableBoat
    {
        public int BoatId;
        public string Name = "";
        public Vector3 Position;
        public float Yaw;
        public float Throttle;   // -1..1
        public float SpeedMps;
        public float HullHp = 100f;
        public float Fuel = 100f;
        public bool IsBoarded;
        public Vector2 Moor;      // harbor pier XZ it is tied to
    }

    public struct WaterRipple { public Vector3 Center; public float Age; public float Life; public bool Active; }

    public sealed class SeasonState
    {
        public Season Current = Season.Spring;
        public float TempC = 15f;
        public float Snow;     // 0..1 ground accumulation
        public float Frost;    // 0..1 ground frost scalar
        public float Wetness;  // 0..1 wet-surface darkening
    }

    public struct LightningStrike
    {
        public Vector3 WorldPos;
        public float FlashIntensity; // decays 1 -> 0
        public float ThunderDelaySec;
        public float Age;
        public bool Active;
    }

    /// <summary>Pure physics/classification — no Godot nodes, so the self-test can call them directly.</summary>
    public static class WeatherWaterMath
    {
        public const float SeaLevel = 0f;
        public const float WadeDepth = 0.2f;   // foot submersion where wading starts
        public const float SwimDepth = 1.1f;   // deeper than this = swimming + buoyancy

        /// <summary>Water depth at a spot = sea surface minus ground elevation (<=0 means dry land).</summary>
        public static float DepthAt(float groundY) => SeaLevel - groundY;

        public static ImmersionState Classify(float depth)
        {
            if (depth > SwimDepth) return ImmersionState.Swimming;
            if (depth >= WadeDepth) return ImmersionState.Wading;
            return ImmersionState.Dry;
        }

        /// <summary>Speed-of-sound thunder lag after the flash.</summary>
        public static float ThunderDelay(float distanceMeters) => distanceMeters / 343f;

        /// <summary>Season from elapsed world days: one season per 7 in-world days.</summary>
        public static Season SeasonForDay(float day) => (Season)(((int)(day / 7f)) % 4);

        public static float SeasonTempC(Season s) => s switch
        {
            Season.Spring => 15f,
            Season.Summer => 28f,
            Season.Autumn => 11f,
            _ => -2f,
        };

        /// <summary>Advance a boat one step; clamps at the shoreline where the ground rises above wading depth.</summary>
        public static (Vector3 pos, float speed, bool stopped) StepBoat(
            Vector3 pos, float yaw, float throttle, float speed, float dt, System.Func<float, float, float> sampleGround)
        {
            var target = throttle * 9f;                       // max ~9 m/s
            speed = Mathf.Lerp(speed, target, 1f - Mathf.Exp(-1.8f * dt));
            var fwd = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            var next = pos + fwd * speed * dt;
            var ground = sampleGround(next.X, next.Z);
            if (DepthAt(ground) < WadeDepth) return (pos, 0f, true); // ran aground: stop, hold position
            next.Y = SeaLevel;                                        // hull sits on the surface
            return (next, speed, false);
        }
    }
}
