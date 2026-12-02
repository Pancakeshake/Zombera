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

    /// <summary>Evaluated atmosphere state shared by ZomberaSceneBuilder and live Forward+ weather continuity.</summary>
    public readonly struct AtmosphereLightingState
    {
        public readonly float SimHours, SunElev, DuskFactor, NightFactor;
        public readonly float SunPitchDeg, SunYawDeg, SunEnergy, SkyFillEnergy;
        public readonly float AmbientEnergy, AmbientSkyContribution;
        public readonly float FogDensity, VolumetricFogDensity, FogSkyAffect, FogHeightDensity, FogAerialPerspective;
        public readonly Color SunColor, SkyFillColor, AmbientColor, FogColor, WaterSkyColor, GroundColor;

        public AtmosphereLightingState(
            float simHours, float sunElev, float duskFactor, float nightFactor,
            float sunPitchDeg, float sunYawDeg, float sunEnergy, float skyFillEnergy,
            float ambientEnergy, float ambientSkyContribution,
            float fogDensity, float volumetricFogDensity, float fogSkyAffect, float fogHeightDensity, float fogAerialPerspective,
            Color sunColor, Color skyFillColor, Color ambientColor, Color fogColor, Color waterSkyColor, Color groundColor)
        {
            SimHours = simHours; SunElev = sunElev; DuskFactor = duskFactor; NightFactor = nightFactor;
            SunPitchDeg = sunPitchDeg; SunYawDeg = sunYawDeg; SunEnergy = sunEnergy; SkyFillEnergy = skyFillEnergy;
            AmbientEnergy = ambientEnergy; AmbientSkyContribution = ambientSkyContribution;
            FogDensity = fogDensity; VolumetricFogDensity = volumetricFogDensity; FogSkyAffect = fogSkyAffect;
            FogHeightDensity = fogHeightDensity; FogAerialPerspective = fogAerialPerspective;
            SunColor = sunColor; SkyFillColor = skyFillColor; AmbientColor = ambientColor;
            FogColor = fogColor; WaterSkyColor = waterSkyColor; GroundColor = groundColor;
        }
    }

    /// <summary>
    /// Pure, deterministic day/dusk/night/overcast/ocean atmosphere curve (W3-A4):
    /// - 06:30 warm sunrise gold, 13:00 crisp daylight, 18:00 deep amber-slate dusk, 22:30 true dark midnight-navy
    ///   (strictly darker than 18:00 dusk with zero pale-lavender glare and night-synced water sky_color).
    /// - Constant street haze across Clear -> Overcast (eliminates Probe 17 Stage I -> Stage III fog pop).
    /// </summary>
    public static class WeatherAtmosphereCurve
    {
        public static readonly Color StormDayTop = new(0.14f, 0.15f, 0.18f);
        public static readonly Color StormDayHorizon = new(0.36f, 0.40f, 0.45f);
        public static readonly Color StormDayBase = new(0.08f, 0.10f, 0.14f);
        public static readonly Color StormDayMid = new(0.24f, 0.28f, 0.34f);
        public static readonly Color StormDayEdge = new(0.66f, 0.72f, 0.78f);

        public static readonly Color StormNightTop = new(0.014f, 0.022f, 0.052f);
        public static readonly Color StormNightHorizon = new(0.028f, 0.046f, 0.092f);
        public static readonly Color StormNightBase = new(0.012f, 0.018f, 0.042f);
        public static readonly Color StormNightMid = new(0.036f, 0.056f, 0.105f);
        public static readonly Color StormNightEdge = new(0.11f, 0.17f, 0.28f);

        public static float ComputeNightFactor(float simHours)
        {
            var h = ((simHours % 24f) + 24f) % 24f;
            var elev = Mathf.Sin((h - 6f) / 12f * Mathf.Pi);
            return SmoothStep(0.06f, -0.34f, elev);
        }

        public static AtmosphereLightingState Evaluate(float simHours, WeatherPreset weather, bool overWater)
        {
            var h = ((simHours % 24f) + 24f) % 24f;
            var elev = Mathf.Sin((h - 6f) / 12f * Mathf.Pi);
            var night = SmoothStep(0.06f, -0.34f, elev);
            var dusk = (1f - Mathf.Clamp(Mathf.Abs(elev) * 2.5f, 0f, 1f)) * (1f - night * 0.85f);
            var storm = weather == WeatherPreset.Storm;
            var overcast = weather == WeatherPreset.Overcast;
            var weatherDim = storm ? 0.36f : overcast ? 0.80f : 1.0f;

            var dayPitch = Mathf.Lerp(-9f, -68f, Mathf.Clamp(elev, 0f, 1f));
            var dayYaw = Mathf.Lerp(-120f, 120f, Mathf.Clamp((h - 6f) / 12f, 0f, 1f));
            var pitch = night > 0.5f ? -32f : dayPitch;
            var yaw = night > 0.5f ? -52f : dayYaw;

            var daySunCol = new Color(1.0f, 0.96f, 0.88f).Lerp(new Color(1.0f, 0.54f, 0.26f), dusk * 0.78f);
            var nightSunCol = (storm || overWater) ? new Color(0.24f, 0.36f, 0.66f) : new Color(0.42f, 0.54f, 0.84f);
            var sunCol = daySunCol.Lerp(nightSunCol, night);

            var daySunEnergy = Mathf.Lerp(0.95f, 1.98f, Mathf.Clamp(elev, 0f, 1f)) * (1f + 0.18f * dusk) * weatherDim;
            var nightSunEnergy = storm ? 0.12f : (overWater ? 0.22f : 0.40f);
            var sunEnergy = Mathf.Lerp(daySunEnergy, nightSunEnergy, night);

            var skyFillCol = new Color(0.64f, 0.74f, 0.94f).Lerp(
                (storm || overWater) ? new Color(0.14f, 0.22f, 0.44f) : new Color(0.32f, 0.44f, 0.70f), night);
            var dayFillEnergy = storm ? 0f : (0.34f + 0.08f * dusk);
            var nightFillEnergy = storm ? 0.02f : (overWater ? 0.04f : 0.17f);
            var skyFillEnergy = Mathf.Lerp(dayFillEnergy, nightFillEnergy, night);

            var dayAmbCol = storm
                ? new Color(0.22f, 0.26f, 0.34f).Lerp(new Color(0.16f, 0.20f, 0.27f), dusk * 0.80f)
                : new Color(0.30f, 0.36f, 0.46f).Lerp(new Color(0.56f, 0.52f, 0.54f), dusk * 0.7f);
            var nightAmbCol = (storm || overWater) ? new Color(0.045f, 0.075f, 0.155f) : new Color(0.11f, 0.16f, 0.27f);
            var ambCol = dayAmbCol.Lerp(nightAmbCol, night);

            var dayAmbEnergy = storm
                ? Mathf.Lerp(0.84f, 0.62f, dusk)
                : Mathf.Lerp(1.02f, 1.75f, dusk) * (overcast ? 0.92f : 1.0f);
            var nightAmbEnergy = (storm || overWater) ? 0.40f : 0.82f;
            var ambEnergy = Mathf.Lerp(dayAmbEnergy, nightAmbEnergy, night);
            var ambSkyContrib = Mathf.Lerp(storm ? Mathf.Lerp(0.45f, 0.14f, dusk) : Mathf.Lerp(0.80f, 0.18f, dusk), (storm || overWater) ? 0.04f : 0.08f, night);

            // Constant street clarity across Clear -> Overcast (zero Stage I -> Stage III haze pop on Probe 17).
            var fogDensity = storm ? (night > 0.5f ? 0.00048f : 0.00066f) : overcast ? 0.00022f : (night > 0.5f ? 0.00042f : 0.00018f);
            var volDensity = storm ? (night > 0.5f ? 0.0014f : 0.0024f) : overcast ? 0.00075f : (night > 0.5f ? 0.0010f : 0.00060f);
            var fogSkyAffect = storm ? (night > 0.5f ? 0.16f : 0.14f) : 0.34f;
            var fogHeightDensity = storm ? 0.0022f : overcast ? 0.0011f : 0.0010f;
            var fogAerial = storm ? 0.18f : (night > 0.5f ? 0.14f : 0.25f);

            var dayFogCol = storm
                ? new Color(0.22f, 0.26f, 0.32f).Lerp(new Color(0.14f, 0.17f, 0.23f), dusk * 0.75f)
                : new Color(0.66f, 0.75f, 0.86f).Lerp(new Color(0.84f, 0.62f, 0.44f), dusk * 0.65f);
            var nightFogCol = (storm || overWater) ? new Color(0.025f, 0.042f, 0.090f) : new Color(0.042f, 0.064f, 0.120f);
            var fogCol = dayFogCol.Lerp(nightFogCol, night);

            // Drives water_forward_plus.gdshader sky_color so 06:30 warms, 13:00 reflects crisp sea sky,
            // 18:00 dusk storm settles into moody slate (no white-out), and 22:30 enters true midnight-navy.
            var dayWaterSky = storm
                ? new Color(0.18f, 0.22f, 0.28f).Lerp(new Color(0.11f, 0.14f, 0.19f), dusk)
                : new Color(0.38f, 0.54f, 0.72f).Lerp(new Color(0.76f, 0.56f, 0.40f), dusk * 0.85f);
            var nightWaterSky = new Color(0.032f, 0.058f, 0.125f);
            var waterSkyCol = dayWaterSky.Lerp(nightWaterSky, night);

            var groundCol = new Color(0.18f, 0.19f, 0.17f).Lerp(new Color(0.32f, 0.25f, 0.20f), dusk)
                .Lerp(new Color(0.03f, 0.045f, 0.085f), night);

            return new AtmosphereLightingState(
                h, elev, dusk, night, pitch, yaw, sunEnergy, skyFillEnergy, ambEnergy, ambSkyContrib,
                fogDensity, volDensity, fogSkyAffect, fogHeightDensity, fogAerial,
                sunCol, skyFillCol, ambCol, fogCol, waterSkyCol, groundCol);
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            var t = Mathf.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
