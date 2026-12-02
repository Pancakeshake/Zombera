// GodotAudioSemanticCatalog.cs — Lane A22 + Lane L18: Expanded real-clip semantic bank routing
// across all 5 footstep surfaces (Asphalt, Grass/Dirt, Wood/Interior, Wet/Puddle, Gravel),
// per-cue 3D spatial attenuation + priority profiles, indoor/outdoor weapon reflection & tail
// cues, interior rain-on-roof & horde swell procedural fallbacks, and zero-cost Dummy stubs.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct SpatialCueProfile
    {
        public readonly float MaxDistanceM;
        public readonly float UnitSizeM;
        public readonly AudioStreamPlayer3D.AttenuationModelEnum AttenuationModel;
        public readonly float BaseVolumeDb;
        public readonly float CutoffHz;

        public SpatialCueProfile(
            float maxDistanceM, float unitSizeM,
            AudioStreamPlayer3D.AttenuationModelEnum model, float baseVolumeDb, float cutoffHz = 5500f)
        {
            MaxDistanceM = maxDistanceM;
            UnitSizeM = unitSizeM;
            AttenuationModel = model;
            BaseVolumeDb = baseVolumeDb;
            CutoffHz = cutoffHz;
        }
    }

    public static class GodotAudioSemanticCatalog
    {
        private const int SampleRateHz = 22050;

        private static readonly SpatialCueProfile DefaultProfile = new(
            48f, 5.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -3.0f, 5200f);

        private static readonly Dictionary<string, (string Primary, string Fallback)> CueBanks =
            new(StringComparer.OrdinalIgnoreCase)
            {
                // Firearms & reloads
                ["gunshot"] = ("Gun.Pistol", "Gunshot"),
                ["pistol_shot"] = ("Gun.PistolFire", "Gun.Pistol"),
                ["rifle_shot"] = ("Gun.Pistol", "Gunshot"),
                ["shotgun_shot"] = ("Gun.ShotgunFire", "Gun.Shotgun"),
                ["sniper_shot"] = ("Gun.SuppressedFire", "Gun.Suppressed"),
                ["reload_click"] = ("Gun.Reload", "Gun.ReloadDone"),
                ["gun_reload"] = ("Gun.Reload", "Gun.ReloadDone"),
                ["dry_fire"] = ("Gun.DryFire", "Gun.Reload"),
                ["magazine_click"] = ("Gun.ReloadDone", "Gun.Reload"),
                // Vehicles, sirens, tires & aircraft
                ["engine_hum"] = ("Car.EngineLoop", "Vehicle.Engine"),
                ["vehicle_horn"] = ("Vehicle.Horn", "Car.Horn"),
                ["car_horn"] = ("Car.Horn", "Vehicle.Horn"),
                ["horn"] = ("Vehicle.Horn", "Car.Horn"),
                ["police_siren"] = ("Voice.AlarmShout", "Vehicle.Horn"),
                ["siren"] = ("Voice.AlarmShout", "Vehicle.Horn"),
                ["tire_screech"] = ("Vehicle.Crash", "Vehicle.Engine"),
                ["skid"] = ("Vehicle.Crash", "Vehicle.Engine"),
                ["helicopter_rotor"] = ("Vehicle.Engine", "Ambience.Wind"),
                ["heli_rotor"] = ("Vehicle.Engine", "Ambience.Wind"),
                // Fire, Molotov, glass & fortifications
                ["campfire_crackle"] = ("Fire.Loop", null),
                ["campfire"] = ("Fire.Loop", null),
                ["fire_extinguish"] = ("Fire.Loop", null),
                ["molotov_shatter"] = ("Explosion", "Fire.Loop"),
                ["molotov_break"] = ("Explosion", "Fire.Loop"),
                ["glass_shatter"] = ("Bullet.ImpactWorld", "Vehicle.Crash"),
                ["window_break"] = ("Bullet.ImpactWorld", "Vehicle.Crash"),
                ["barricade_hammer"] = ("Build.Place", "Melee.Hit"),
                ["hammer_nail"] = ("Build.Place", "Melee.Hit"),
                ["break_place"] = ("Build.Place", null),
                ["build_place"] = ("Build.Place", null),
                // Horses & animals
                ["hoof_step"] = ("Animal.Horse", "Footstep.Dirt"),
                ["horse_gallop"] = ("Animal.Horse", "Footstep.Dirt"),
                ["horse_whinny"] = ("Animal.Horse", null),
                ["horse_neigh"] = ("Animal.Horse", null),
                // Melee & 5-surface footsteps
                ["melee_hit"] = ("Melee.Hit", "Melee.HitFlesh"),
                ["melee_swing"] = ("Melee.Swing", null),
                ["melee_parry"] = ("Melee.Parry", "Melee.Block"),
                ["footstep"] = ("Footstep.Asphalt", "Footstep.Concrete"),
                ["footstep_asphalt"] = ("Footstep.Asphalt", "Footstep.Concrete"),
                ["footstep_grass"] = ("Footstep.Grass", "Footstep.Dirt"),
                ["footstep_dirt"] = ("Footstep.Dirt", "Footstep.Grass"),
                ["footstep_wood"] = ("Footstep.Wood", "Footstep.Concrete"),
                ["footstep_wet"] = ("Footstep.Water", "Footstep.Concrete"),
                ["footstep_water"] = ("Footstep.Water", "Footstep.Concrete"),
                ["footstep_gravel"] = ("Footstep.Gravel", "Footstep.Dirt"),
                // Zombies, doors, loot, weather & UI
                ["zombie_groan"] = ("Zombie.Groan", null),
                ["zombie_rise"] = ("Zombie.Rise", "Zombie.Groan"),
                ["zombie_attack"] = ("Zombie.Attack", "Zombie.Groan"),
                ["zombie_death"] = ("Zombie.Death", "Body.Fall"),
                ["door_open"] = ("Door.Open", null),
                ["door_close"] = ("Door.Close", "Door.Open"),
                ["loot_open"] = ("Loot.Pickup", null),
                ["ui_click"] = ("Ui.Click", null),
                ["wanted_alert"] = ("Ui.Alert", "Voice.AlarmShout"),
                ["rain_bed"] = ("Ambience.Rain", "Ambience.Wind"),
                ["thunder_clap"] = ("Ambience.Thunder", "Explosion"),
            };

        private static readonly Dictionary<string, SpatialCueProfile> Profiles =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["gunshot"] = new(135f, 12.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -0.5f, 8800f),
                ["pistol_shot"] = new(120f, 11.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -1.0f, 8400f),
                ["rifle_shot"] = new(145f, 13.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, 0.0f, 9200f),
                ["shotgun_shot"] = new(130f, 12.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, 0.0f, 8200f),
                ["sniper_shot"] = new(60f, 6.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -3.5f, 6200f),
                ["gunshot_indoor_reflect"] = new(48f, 5.5f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -7.5f, 3400f),
                ["gunshot_outdoor_tail"] = new(168f, 15.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -6.5f, 2600f),
                ["police_siren"] = new(130f, 13.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -2.0f, 6200f),
                ["siren"] = new(130f, 13.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -2.0f, 6200f),
                ["helicopter_rotor"] = new(150f, 16.0f, AudioStreamPlayer3D.AttenuationModelEnum.Logarithmic, -3.5f, 4400f),
                ["heli_rotor"] = new(150f, 16.0f, AudioStreamPlayer3D.AttenuationModelEnum.Logarithmic, -3.5f, 4400f),
                ["vehicle_horn"] = new(92f, 9.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -2.0f, 6000f),
                ["car_horn"] = new(92f, 9.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -2.0f, 6000f),
                ["horn"] = new(92f, 9.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -2.0f, 6000f),
                ["molotov_shatter"] = new(85f, 8.5f, AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, -1.5f, 6500f),
                ["tire_screech"] = new(65f, 6.5f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -3.5f, 6400f),
                ["glass_shatter"] = new(55f, 6.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -2.5f, 7600f),
                ["barricade_hammer"] = new(54f, 5.5f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -2.5f, 5600f),
                ["horse_gallop"] = new(48f, 5.2f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -3.5f, 4800f),
                ["horse_whinny"] = new(62f, 6.5f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -2.5f, 5800f),
                ["zombie_groan"] = new(44f, 5.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -3.5f, 4400f),
                ["zombie_attack"] = new(46f, 5.5f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -2.0f, 5200f),
                ["zombie_death"] = new(40f, 4.8f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -3.0f, 4600f),
                ["campfire_crackle"] = new(24f, 3.2f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -6.5f, 4800f),
                ["reload_click"] = new(22f, 2.8f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -4.0f, 6800f),
                ["footstep"] = new(24f, 3.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -5.0f, 4800f),
                ["footstep_asphalt"] = new(26f, 3.2f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -4.5f, 5600f),
                ["footstep_grass"] = new(18f, 2.4f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -6.5f, 3600f),
                ["footstep_wood"] = new(24f, 3.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -4.2f, 4400f),
                ["footstep_wet"] = new(26f, 3.2f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -3.5f, 6200f),
                ["footstep_gravel"] = new(26f, 3.2f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -4.8f, 6400f),
                ["loot_open"] = new(24f, 3.0f, AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance, -4.5f, 5200f),
            };

        public static int SemanticMappingCount => CueBanks.Count;

        public static bool TryResolveRealBank(string cueKey, SoundCatalog catalog, out string resolvedBank)
        {
            resolvedBank = null;
            if (catalog == null || string.IsNullOrEmpty(cueKey) || !CueBanks.TryGetValue(cueKey, out var pair))
                return false;

            var primary = catalog.Clips(pair.Primary);
            if (primary != null && primary.Count > 0) { resolvedBank = pair.Primary; return true; }

            if (!string.IsNullOrEmpty(pair.Fallback))
            {
                var fb = catalog.Clips(pair.Fallback);
                if (fb != null && fb.Count > 0) { resolvedBank = pair.Fallback; return true; }
            }
            return false;
        }

        public static SpatialCueProfile GetSpatialProfile(string cueKey) =>
            !string.IsNullOrEmpty(cueKey) && Profiles.TryGetValue(cueKey, out var prof) ? prof : DefaultProfile;

        public static (int Priority, SpatialVoiceCategory Category, float DurationSec) GetVoiceMeta(string cueKey)
        {
            if (string.IsNullOrEmpty(cueKey)) return (50, SpatialVoiceCategory.Environment, 0.35f);
            if (GodotIndoorAcousticsController.IsWeaponFireCue(cueKey))
                return (95, SpatialVoiceCategory.Weapon, 0.45f);
            if (cueKey == "gunshot_indoor_reflect" || cueKey == "gunshot_outdoor_tail")
                return (75, SpatialVoiceCategory.Weapon, 0.55f);
            if (cueKey.StartsWith("footstep", StringComparison.OrdinalIgnoreCase))
                return (60, SpatialVoiceCategory.Footstep, 0.22f);
            if (cueKey == "zombie_attack")
                return (70, SpatialVoiceCategory.ZombieAttack, 0.55f);
            if (cueKey.StartsWith("zombie", StringComparison.OrdinalIgnoreCase))
                return (45, SpatialVoiceCategory.ZombieGroan, 0.95f);
            if (cueKey.StartsWith("melee", StringComparison.OrdinalIgnoreCase))
                return (80, SpatialVoiceCategory.Melee, 0.28f);
            if (cueKey.Contains("horn") || cueKey.Contains("siren") || cueKey.Contains("engine"))
                return (65, SpatialVoiceCategory.Vehicle, 0.65f);
            return (55, SpatialVoiceCategory.Environment, 0.38f);
        }

        public static void RegisterExtendedProceduralCues(
            Dictionary<string, AudioStreamWav> dst, bool dummyMinimal = false)
        {
            if (dummyMinimal)
            {
                var stub = BuildMinimalDummyStub();
                string[] keys =
                {
                    "vehicle_horn", "car_horn", "horn", "police_siren", "siren", "tire_screech",
                    "helicopter_rotor", "campfire_crackle", "horse_gallop", "horse_whinny",
                    "glass_shatter", "barricade_hammer", "reload_click", "molotov_shatter",
                    "footstep_asphalt", "footstep_grass", "footstep_wood", "footstep_wet", "footstep_gravel",
                    "gunshot_indoor_reflect", "gunshot_outdoor_tail"
                };
                for (var i = 0; i < keys.Length; i++) dst[keys[i]] = stub;
                return;
            }

            dst["vehicle_horn"] = BuildDualTone(0.42f, 415f, 523.25f, 0.34f);
            dst["car_horn"] = dst["vehicle_horn"];
            dst["horn"] = dst["vehicle_horn"];
            dst["police_siren"] = BuildSirenWail(0.85f, 620f, 1180f, 0.32f);
            dst["siren"] = dst["police_siren"];
            dst["tire_screech"] = BuildChirpNoise(0.45f, 1680f, 1240f, 0.45f, 0.30f, 911);
            dst["helicopter_rotor"] = BuildRotorChop(0.60f, 17f, 0.32f, 912);
            dst["campfire_crackle"] = BuildCrackleBurst(0.50f, 0.28f, 913);
            dst["horse_gallop"] = BuildQuadHoof(0.36f, 0.36f);
            dst["horse_whinny"] = BuildSirenWail(0.55f, 1080f, 520f, 0.30f);
            dst["glass_shatter"] = BuildChirpNoise(0.32f, 3600f, 2100f, 0.72f, 0.40f, 914);
            dst["barricade_hammer"] = BuildQuadHoof(0.22f, 0.46f);
            dst["reload_click"] = BuildChirpNoise(0.11f, 2200f, 980f, 0.35f, 0.34f, 915);
            dst["molotov_shatter"] = BuildChirpNoise(0.48f, 2900f, 340f, 0.78f, 0.44f, 916);
            // 5 distinct procedural surface footsteps
            dst["footstep_asphalt"] = BuildChirpNoise(0.08f, 240f, 92f, 0.38f, 0.34f, 921);
            dst["footstep_grass"] = BuildChirpNoise(0.10f, 110f, 62f, 0.74f, 0.24f, 922);
            dst["footstep_wood"] = BuildDualTone(0.09f, 165f, 248f, 0.36f);
            dst["footstep_wet"] = BuildChirpNoise(0.13f, 880f, 320f, 0.85f, 0.34f, 924);
            dst["footstep_gravel"] = BuildCrackleBurst(0.11f, 0.34f, 925);
            // Indoor reflection slap vs open-air rolling gunshot tail
            dst["gunshot_indoor_reflect"] = BuildChirpNoise(0.16f, 640f, 210f, 0.82f, 0.42f, 931);
            dst["gunshot_outdoor_tail"] = BuildChirpNoise(0.48f, 210f, 68f, 0.88f, 0.46f, 932);
        }

        public static AudioStreamWav BuildMinimalDummyStub() =>
            WrapWav(new byte[128], false, 64);

        public static AudioStreamWav BuildInteriorRoofRainLoop(float sec, float gain, int seed)
        {
            var count = Math.Max(512, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            float lp1 = 0f, lp2 = 0f;
            for (var i = 0; i < count; i++)
            {
                var white = (float)rng.NextDouble() * 2f - 1f;
                lp1 = lp1 * 0.89f + white * 0.11f;
                lp2 = lp2 * 0.93f + lp1 * 0.07f; // Warm roof resonance low-pass
                var drop = rng.Next(0, 95) == 0 ? white * 0.38f : 0f;
                var val = (lp2 * 1.4f + drop * 0.35f) * gain;
                WritePcm(pcm, i, val);
            }
            return WrapWav(pcm, true, count);
        }

        public static AudioStreamWav BuildHordeSwellLoop(float sec, float gain, int seed)
        {
            var count = Math.Max(512, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / SampleRateHz;
                var swell = 0.55f + 0.45f * MathF.Sin(Mathf.Tau * 0.55f * t);
                var voiceA = MathF.Sin(Mathf.Tau * (76f + 6f * MathF.Sin(Mathf.Tau * 0.35f * t)) * t);
                var voiceB = MathF.Sin(Mathf.Tau * (104f - 5f * MathF.Cos(Mathf.Tau * 0.48f * t)) * t);
                var rasp = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.86f + rasp * 0.14f;
                WritePcm(pcm, i, (voiceA * 0.42f + voiceB * 0.32f + lp * 0.45f) * swell * gain);
            }
            return WrapWav(pcm, true, count);
        }

        private static AudioStreamWav BuildDualTone(float sec, float f1, float f2, float gain)
        {
            var n = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[n * 2];
            for (var i = 0; i < n; i++)
            {
                var t = (float)i / n;
                var env = MathF.Min(1f, t * 22f) * MathF.Min(1f, (1f - t) * 14f);
                var s = 0.5f * MathF.Sin(Mathf.Tau * f1 * i / SampleRateHz)
                      + 0.5f * MathF.Sin(Mathf.Tau * f2 * i / SampleRateHz);
                WritePcm(pcm, i, s * env * gain);
            }
            return WrapWav(pcm, false, n);
        }

        private static AudioStreamWav BuildSirenWail(float sec, float fLo, float fHi, float gain)
        {
            var n = Math.Max(128, (int)(SampleRateHz * sec));
            var pcm = new byte[n * 2];
            var phase = 0.0;
            for (var i = 0; i < n; i++)
            {
                var t = (float)i / n;
                var freq = fLo + (fHi - fLo) * (0.5f - 0.5f * MathF.Cos(Mathf.Tau * t));
                phase += Mathf.Tau * freq / SampleRateHz;
                WritePcm(pcm, i, MathF.Sin((float)phase) * MathF.Sin(MathF.PI * t) * gain);
            }
            return WrapWav(pcm, false, n);
        }

        private static AudioStreamWav BuildChirpNoise(float sec, float f0, float f1, float noiseMix, float gain, int seed)
        {
            var n = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[n * 2];
            var rng = new Random(seed);
            var phase = 0.0;
            for (var i = 0; i < n; i++)
            {
                var t = (float)i / n;
                phase += Mathf.Tau * (f0 + (f1 - f0) * t) / SampleRateHz;
                var env = MathF.Exp(-t * 4.8f) * MathF.Min(1f, i / 20f);
                var nz = ((float)rng.NextDouble() * 2f - 1f) * noiseMix;
                WritePcm(pcm, i, (MathF.Sin((float)phase) * (1f - noiseMix) + nz) * env * gain);
            }
            return WrapWav(pcm, false, n);
        }

        private static AudioStreamWav BuildRotorChop(float sec, float bladeHz, float gain, int seed)
        {
            var n = Math.Max(256, (int)(SampleRateHz * sec));
            var pcm = new byte[n * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < n; i++)
            {
                var raw = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.82f + raw * 0.18f;
                var chop = 0.35f + 0.65f * MathF.Pow(0.5f + 0.5f * MathF.Sin(Mathf.Tau * bladeHz * i / SampleRateHz), 2f);
                var bass = MathF.Sin(Mathf.Tau * 68f * i / SampleRateHz) * 0.35f;
                WritePcm(pcm, i, (lp * 0.75f + bass) * chop * gain);
            }
            return WrapWav(pcm, true, n);
        }

        private static AudioStreamWav BuildCrackleBurst(float sec, float gain, int seed)
        {
            var n = Math.Max(128, (int)(SampleRateHz * sec));
            var pcm = new byte[n * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < n; i++)
            {
                var raw = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.88f + raw * 0.12f;
                var pop = rng.Next(0, 140) == 0 ? raw * 0.9f : 0f;
                WritePcm(pcm, i, (lp * 0.5f + pop) * gain);
            }
            return WrapWav(pcm, false, n);
        }

        private static AudioStreamWav BuildQuadHoof(float sec, float gain)
        {
            var n = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[n * 2];
            var seg = Math.Max(16, n / 4);
            for (var i = 0; i < n; i++)
            {
                var idx = i / seg;
                var local = (float)(i % seg) / seg;
                var freq = 165f + (idx % 2) * 55f;
                var s = MathF.Sin(Mathf.Tau * freq * i / SampleRateHz) * MathF.Exp(-local * 10f);
                WritePcm(pcm, i, s * gain);
            }
            return WrapWav(pcm, false, n);
        }

        private static void WritePcm(byte[] dst, int idx, float val)
        {
            var s = (short)Math.Clamp((int)(val * 32767f), short.MinValue, short.MaxValue);
            var o = idx * 2;
            dst[o] = (byte)(s & 0xFF);
            dst[o + 1] = (byte)((s >> 8) & 0xFF);
        }

        private static AudioStreamWav WrapWav(byte[] pcm, bool loop, int count) => new()
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRateHz,
            Stereo = false,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopBegin = 0,
            LoopEnd = loop ? count : 0,
            Data = pcm
        };
    }
}
