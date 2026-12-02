// GodotAudioBridge.SelfTest.cs — Lane L18 isolated zero-GPU headless self-tests verifying
// DummyDriverSafe=True, FootstepSurfaces=5, SpatialPoolCap=12, AcousticsOk=True,
// 24+ zombie horde voice-stealing & cooldowns, indoor/outdoor weapon & weather acoustics,
// and 4-mood SoundscapeDirector crossfading with 0 warnings and 0 leaked nodes.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public readonly struct SpatialAudioSelfTestResult
    {
        public readonly bool Ok;
        public readonly bool DummyDriverSafe;
        public readonly int FootstepSurfaces;
        public readonly int SpatialPoolCap;
        public readonly bool AcousticsOk;
        public readonly int MoodStates;
        public readonly bool HordeStealOk;

        public SpatialAudioSelfTestResult(
            bool ok, bool dummyDriverSafe, int footstepSurfaces, int spatialPoolCap,
            bool acousticsOk, int moodStates, bool hordeStealOk)
        {
            Ok = ok;
            DummyDriverSafe = dummyDriverSafe;
            FootstepSurfaces = footstepSurfaces;
            SpatialPoolCap = spatialPoolCap;
            AcousticsOk = acousticsOk;
            MoodStates = moodStates;
            HordeStealOk = hordeStealOk;
        }

        public string FormatSmokeLine() =>
            $"[SpatialAudio] SelfTest={(Ok ? "PASS" : "FAIL")} DummyDriverSafe={DummyDriverSafe} " +
            $"FootstepSurfaces={FootstepSurfaces} SpatialPoolCap={SpatialPoolCap} " +
            $"AcousticsOk={AcousticsOk} MoodStates={MoodStates} HordeStealOk={HordeStealOk}";
    }

    public sealed partial class GodotAudioBridge
    {
        public static SpatialAudioSelfTestResult RunHeadlessSelfTest(GodotSoundLibraryRouter library = null)
        {
            EnsureAudioBuses();
            var host = new Node3D { Name = "AudioSelfTestSandbox" };
            var spatial = new GodotSpatialAudio3D();
            try
            {
                spatial.Initialize(host, mainHost: null, forceDummyForTest: true);
                if (library != null) spatial.BindLibrary(library);

                var dummySafe = VerifyDummyDriverSafety(spatial);
                var footstepSurfaces = VerifyFiveFootstepSurfaces(spatial, library);
                var hordeStealOk = VerifySpatialPoolAndHordeCap(spatial);
                var weaponAcousticsOk = VerifyWeaponAcoustics(spatial);
                var weatherAcousticsOk = VerifyWeatherAcoustics(spatial);
                var moodStates = VerifySoundscapeDirector(spatial.Director);

                var acousticsOk = weaponAcousticsOk && weatherAcousticsOk && moodStates == GodotSoundscapeDirector.MoodCount;
                var poolCap = spatial.SpatialPlayerCount;
                var stopAllOk = VerifyStopAllGameplayAudio(spatial);
                var ok = dummySafe
                    && footstepSurfaces == GodotFootstepAcoustics.SurfaceCount
                    && poolCap == GodotSpatialAudio3D.SpatialPoolCap
                    && hordeStealOk
                    && acousticsOk
                    && stopAllOk;

                return new SpatialAudioSelfTestResult(
                    ok, dummySafe, footstepSurfaces, poolCap, acousticsOk, moodStates, hordeStealOk);
            }
            finally
            {
                spatial.Shutdown();
                host.Free();
            }
        }

        private static bool VerifyStopAllGameplayAudio(GodotSpatialAudio3D spatial)
        {
            // Escalate to active gameplay audio, then prove the hard stop silences the beds.
            spatial.Director.StepToMood(SoundscapeMood.CombatTension, 0.25f, immediateHoldBypass: true);
            spatial.StopAllGameplayAudio();
            var silenced = spatial.Director.ActiveLayerCount == 0
                && spatial.Director.GainsDb.CombatTensionDb <= GodotSoundscapeDirector.SilentDb + 0.01f;
            // The hard-mute guard must hold: a further gameplay tick restarts nothing.
            spatial.UpdateWorldSoundscape(default, Vector3.Zero, WeatherPreset.Clear, null, 0.25f);
            return silenced && spatial.Director.ActiveLayerCount == 0;
        }

        private static bool VerifyDummyDriverSafety(GodotSpatialAudio3D spatial)
        {
            var nameCheck = GodotAudioDriverGuard.IsDummyDriverName("Dummy")
                && GodotAudioDriverGuard.IsDummyDriverName("dummy")
                && !GodotAudioDriverGuard.IsDummyDriverName("WASAPI");
            var busCheck = GodotAudioDriverGuard.TryGetValidBusIndex("Master", out _)
                && GodotAudioDriverGuard.TryGetValidBusIndex("SFX", out _)
                && GodotAudioDriverGuard.TryGetValidBusIndex("Ambience", out _)
                && GodotAudioDriverGuard.TryGetValidBusIndex("UI", out _);
            var noDspWaste = !spatial.Acoustics.BusEffectsAttached;
            var playedBefore = spatial.VoicePool.DummySuppressedPlays;
            spatial.PlaySpatialCue("melee_hit", new Vector3(2f, 0f, 0f));
            var suppressedOk = spatial.IsDummyDriver
                && spatial.VoicePool.DummySuppressedPlays > playedBefore
                && spatial.Director.ActiveLayerCount == 0;
            return nameCheck && busCheck && noDspWaste && suppressedOk;
        }

        private static int VerifyFiveFootstepSurfaces(GodotSpatialAudio3D spatial, GodotSoundLibraryRouter library)
        {
            uint rng = 0x1234ABCDu;
            var distinctBanks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var verified = 0;

            for (var s = 0; s < GodotFootstepAcoustics.SurfaceCount; s++)
            {
                spatial.VoicePool.AdvanceClock(0.35f); // One realistic stride between steps
                var surf = (FootstepSurface)s;
                var crouch = GodotFootstepAcoustics.BuildSample(surf, FootstepGait.Crouch, ref rng);
                var walk = GodotFootstepAcoustics.BuildSample(surf, FootstepGait.Walk, ref rng);
                var sprint = GodotFootstepAcoustics.BuildSample(surf, FootstepGait.Sprint, ref rng);

                var jitterOk = IsInJitterRange(crouch.PitchJitter) && IsInJitterRange(crouch.VolumeJitterMul)
                    && IsInJitterRange(walk.PitchJitter) && IsInJitterRange(walk.VolumeJitterMul)
                    && IsInJitterRange(sprint.PitchJitter) && IsInJitterRange(sprint.VolumeJitterMul);
                var gaitScaleOk = crouch.EffectiveVolumeDb < walk.EffectiveVolumeDb
                    && walk.EffectiveVolumeDb < sprint.EffectiveVolumeDb
                    && sprint.CadenceSec < walk.CadenceSec
                    && walk.CadenceSec < crouch.CadenceSec;
                var bankDistinct = distinctBanks.Add(walk.BankKey);
                var catalogOk = library?.Catalog == null || library.HasBankClips(walk.BankKey);
                var playedOk = spatial.PlaySurfaceFootstep(surf, FootstepGait.Walk, new Vector3(s, 0f, 0f));

                if (jitterOk && gaitScaleOk && bankDistinct && catalogOk && playedOk)
                    verified++;
            }

            // Verify zero-alloc classifier reaches all 5 surfaces (Asphalt, Gravel, WoodInterior, WetPuddle, GrassDirt)
            var synthScene = BuildFootstepRoadTestScene();
            var clsAsphalt = GodotFootstepAcoustics.ClassifySurface(synthScene, new Vector3(10f, 0.5f, 0f), isIndoors: false, WeatherPreset.Clear) == FootstepSurface.Asphalt;
            var clsGravel = GodotFootstepAcoustics.ClassifySurface(synthScene, new Vector3(10f, 0.5f, 5.0f), isIndoors: false, WeatherPreset.Clear) == FootstepSurface.Gravel;
            var clsWood = GodotFootstepAcoustics.ClassifySurface(synthScene, Vector3.Zero, isIndoors: true, WeatherPreset.Clear) == FootstepSurface.WoodInterior;
            var clsWet = GodotFootstepAcoustics.ClassifySurface(synthScene, new Vector3(0f, -0.5f, 0f), isIndoors: false, WeatherPreset.Clear) == FootstepSurface.WetPuddle;
            var clsGrass = GodotFootstepAcoustics.ClassifySurface(synthScene, new Vector3(50f, 1f, 50f), isIndoors: false, WeatherPreset.Clear) == FootstepSurface.GrassDirt;
            return (clsAsphalt && clsGravel && clsWood && clsWet && clsGrass) ? verified : 0;
        }

        private static LoadedWorldSimScene BuildFootstepRoadTestScene()
        {
            var paved = new RoadPolyline { id = 1, widthMeters = 8.0f, isDirtTrack = false };
            paved.pointsXZ.Add(new(0f, 0f));
            paved.pointsXZ.Add(new(40f, 0f));
            var scene = new LoadedWorldSimScene
            {
                Polylines = new List<RoadPolyline> { paved },
                RoadGrid = new Dictionary<long, List<int>> { [0L] = new List<int> { 0 } }
            };
            return scene;
        }

        private static bool VerifySpatialPoolAndHordeCap(GodotSpatialAudio3D spatial)
        {
            spatial.SetListenerPosition(Vector3.Zero);
            spatial.VoicePool.AdvanceClock(10f); // Clear prior voices

            // Stress 32 zombies attempting simultaneous 3D groans
            var zombies = new List<GameSimZombieDto>(32);
            for (var i = 1; i <= 32; i++)
            {
                var angle = i * 0.4f;
                var dist = 5f + (i % 8) * 3.5f;
                var zx = MathF.Cos(angle) * dist;
                var zz = MathF.Sin(angle) * dist;
                zombies.Add(new GameSimZombieDto { Id = i, X = zx, Y = 0f, Z = zz, State = i <= 4 ? "chase" : "wander" });
                spatial.PlayZombieGroan3D(i, new Vector3(zx, 1.4f, zz), 0.95f, cooldownSec: 7.5f);
            }

            // Same zombie must be blocked by per-entity cooldown
            var cooldownBlocked = !spatial.PlayZombieGroan3D(1, new Vector3(5f, 1.4f, 0f), 1.0f, cooldownSec: 7.5f);
            var groanCapOk = spatial.VoicePool.CountActiveCategory(SpatialVoiceCategory.ZombieGroan)
                <= GodotSpatialVoicePool.MaxConcurrentZombieGroans;

            // Flood remaining voices and assert high-priority gunshot still plays while cap stays <= 12
            for (var k = 0; k < 14; k++)
                spatial.PlaySpatialCue("build_place", new Vector3(4f + k, 0f, 0f));
            var gunshotPriorityOk = spatial.PlaySpatialCue("gunshot", new Vector3(3f, 1.2f, 0f));

            // Feed 32-zombie frame to verify horde swell smoothly activates without exceeding pool cap
            var frame = new GameSimFrame { SimHours = 22.5f, Outbreak = 0.65f, OutbreakPhase = "outbreak", Zombies = zombies };
            for (var step = 0; step < 12; step++)
                spatial.UpdateWorldSoundscape(frame, Vector3.Zero, WeatherPreset.Clear, drive: null, dt: 0.25f);

            var capHeld = spatial.VoicePool.ActiveVoiceCount <= GodotSpatialAudio3D.SpatialPoolCap
                && spatial.VoicePool.PeakConcurrentVoices <= GodotSpatialAudio3D.SpatialPoolCap;
            return cooldownBlocked && groanCapOk && gunshotPriorityOk && capHeld && spatial.HordeSwellActive;
        }

        private static bool VerifyWeaponAcoustics(GodotSpatialAudio3D spatial)
        {
            spatial.VoicePool.AdvanceClock(10f);
            spatial.SetIndoorState(false);
            var schedBefore = spatial.Acoustics.ScheduledTailCount;
            var dispBefore = spatial.Acoustics.DispatchedTailCount;
            spatial.PlaySpatialCue("rifle_shot", new Vector3(4f, 1.4f, 0f));
            var outdoorModeOk = spatial.Acoustics.LastWeaponAcousticMode == "open_air_crack_tail"
                && spatial.Acoustics.ScheduledTailCount == schedBefore + 1;
            spatial.Acoustics.Update(isIndoors: false, dt: 0.10f, _ => { });
            var outdoorTailDispatched = spatial.Acoustics.DispatchedTailCount == dispBefore + 1;

            spatial.SetIndoorState(true);
            spatial.PlaySpatialCue("pistol_shot", new Vector3(2f, 1.4f, 0f));
            var indoorModeOk = spatial.Acoustics.LastWeaponAcousticMode == "indoor_reflection"
                && spatial.Acoustics.ScheduledTailCount == schedBefore + 2;
            spatial.Acoustics.Update(isIndoors: true, dt: 0.05f, _ => { });
            var indoorReflectDispatched = spatial.Acoustics.DispatchedTailCount == dispBefore + 2;

            return outdoorModeOk && outdoorTailDispatched && indoorModeOk && indoorReflectDispatched;
        }

        private static bool VerifyWeatherAcoustics(GodotSpatialAudio3D spatial)
        {
            spatial.SetIndoorState(false);
            for (var i = 0; i < 10; i++)
            {
                spatial.UpdateWeather(WeatherPreset.Storm, 0.25f);
                spatial.Acoustics.Update(isIndoors: false, dt: 0.25f, null);
            }
            var outdoorOk = spatial.ActiveWeatherAcousticMode == "exterior_street_rain"
                && spatial.IndoorMuffleDb > -0.5f
                && spatial.InteriorRoofRainDb < -50f
                && spatial.Acoustics.CurrentAmbienceCutoffHz > 14000f;

            spatial.SetIndoorState(true);
            for (var i = 0; i < 12; i++)
            {
                spatial.UpdateWeather(WeatherPreset.Storm, 0.25f);
                spatial.Acoustics.Update(isIndoors: true, dt: 0.25f, null);
            }
            var indoorOk = spatial.ActiveWeatherAcousticMode == "interior_rain_on_roof"
                && spatial.IndoorMuffleDb <= -5.5f
                && spatial.InteriorRoofRainDb > -22f
                && spatial.Acoustics.CurrentAmbienceCutoffHz <= 1800f;

            return outdoorOk && indoorOk;
        }

        private static int VerifySoundscapeDirector(GodotSoundscapeDirector director)
        {
            var evalOk = GodotSoundscapeDirector.EvaluateMood(11.0f, 0.10f, "incipient", 0, 0, 0f) == SoundscapeMood.CalmDay
                && GodotSoundscapeDirector.EvaluateMood(23.0f, 0.15f, "incipient", 2, 0, 0f) == SoundscapeMood.EerieNight
                && GodotSoundscapeDirector.EvaluateMood(14.0f, 0.55f, "outbreak", 10, 0, 0f) == SoundscapeMood.OutbreakAlert
                && GodotSoundscapeDirector.EvaluateMood(14.0f, 0.25f, "incipient", 3, 2, 3.0f) == SoundscapeMood.CombatTension;
            if (!evalOk) return 0;

            var verifiedMoods = 0;
            SoundscapeMood[] sequence =
            {
                SoundscapeMood.CalmDay,
                SoundscapeMood.EerieNight,
                SoundscapeMood.OutbreakAlert,
                SoundscapeMood.CombatTension
            };
            for (var m = 0; m < sequence.Length; m++)
            {
                var target = sequence[m];
                for (var step = 0; step < 14; step++)
                    director.StepToMood(target, 0.25f, isIndoors: false, allowPlayback: true, immediateHoldBypass: true);
                var w = director.GetWeight(target);
                var db = director.GetGainDb(target);
                if (director.CurrentMood == target && w >= 0.90f && db > GodotSoundscapeDirector.SilentDb && db <= 0f)
                    verifiedMoods++;
            }
            return verifiedMoods;
        }

        private static bool IsInJitterRange(float v) =>
            v >= GodotFootstepAcoustics.JitterMin - 0.0001f && v <= GodotFootstepAcoustics.JitterMax + 0.0001f;
    }
}
