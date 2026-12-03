// GodotAudioBridge.cs — Native Godot 4.7 AudioServer bus manager (Master, SFX, Ambience, UI),
// unified L18 spatial soundscape & 10,275-clip semantic library bridge, and procedural fallback
// synthesizer. 100% silent, zero-warning, zero-CPU-waste under --audio-driver Dummy (-Mute).

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotAudioBridge
    {
        private const int SampleRateHz = 22050;
        private const int SfxPoolSize = 6;
        private const int UiPoolSize = 2;
        private const float AmbienceMasterScaleLinear = 0.50f; // Gentle musical score + whisper-quiet light weather beds

        private static readonly string[] RequiredBuses = { "Master", "SFX", "Ambience", "UI" };

        private readonly Dictionary<string, AudioStreamWav> _cues = new(StringComparer.OrdinalIgnoreCase);
        private readonly AudioStreamPlayer[] _sfxPool = new AudioStreamPlayer[SfxPoolSize];
        private readonly AudioStreamPlayer[] _uiPool = new AudioStreamPlayer[UiPoolSize];
        private readonly GodotSpatialAudio3D _spatial = new();
        private readonly GodotSoundLibraryRouter _library = new();

        private Node _root;
        private AudioStreamPlayer _ambiencePlayer;
        private bool _isDummyDriver;
        private int _sfxCursor, _uiCursor, _playedCueCount, _dummySuppressed2DPlays;
        private string _lastCueName = "none";

        public GodotSpatialAudio3D Spatial3D => _spatial;
        public GodotSoundLibraryRouter Library => _library;
        public int PlayedCueCount => _playedCueCount;
        public string LastCueName => _lastCueName;
        public int RegisteredCueCount => _cues.Count + _spatial.RegisteredCueCount;
        public bool IsDummyDriver => _isDummyDriver;

        public bool BusesReady
        {
            get
            {
                for (var i = 0; i < RequiredBuses.Length; i++)
                    if (!GodotAudioDriverGuard.TryGetValidBusIndex(RequiredBuses[i], out _)) return false;
                return true;
            }
        }

        public void Initialize(Node parent, bool forceDummyForTest = false)
        {
            if (parent == null || _root != null) return;
            _isDummyDriver = forceDummyForTest || GodotAudioDriverGuard.DetectDummyOrHeadless();

            EnsureAudioBuses();
            SynthesizeAllCues(_isDummyDriver);

            _root = new Node { Name = "GodotAudioBridge" };
            _root.TreeExiting += Shutdown;
            parent.AddChild(_root);

            var sfxBus = GodotAudioDriverGuard.ResolveSafeBus("SFX");
            var uiBus = GodotAudioDriverGuard.ResolveSafeBus("UI");
            var ambBus = GodotAudioDriverGuard.ResolveSafeBus("Ambience");

            for (var i = 0; i < SfxPoolSize; i++)
                _sfxPool[i] = CreatePlayer($"SfxPlayer_{i}", sfxBus, -4f);
            for (var i = 0; i < UiPoolSize; i++)
                _uiPool[i] = CreatePlayer($"UiPlayer_{i}", uiBus, -6f);

            _ambiencePlayer = CreatePlayer("AmbienceRainPlayer", ambBus, -18f);
            _spatial.Initialize(_root, parent as ZomberaMain, _isDummyDriver);
            _library.Initialize(_root);
            _spatial.BindLibrary(_library);
            _spatial.OnWeatherOrIndoorChanged += HandleWeatherOrIndoorChanged;
        }

        public void Shutdown()
        {
            _spatial.OnWeatherOrIndoorChanged -= HandleWeatherOrIndoorChanged;
            _spatial.Shutdown();
            _library.Shutdown();
            StopAndReleasePlayer(_ambiencePlayer);
            for (var i = 0; i < SfxPoolSize; i++) StopAndReleasePlayer(_sfxPool[i]);
            for (var i = 0; i < UiPoolSize; i++) StopAndReleasePlayer(_uiPool[i]);
            _cues.Clear();
            _root = null;
        }

        public void StopAllGameplayAudio()
        {
            StopAndReleasePlayer(_ambiencePlayer);
            for (var i = 0; i < SfxPoolSize; i++) StopAndReleasePlayer(_sfxPool[i]);
            for (var i = 0; i < UiPoolSize; i++) StopAndReleasePlayer(_uiPool[i]);
            _spatial.StopAllGameplayAudio();
        }

        public void ResumeGameplayAudio() => _spatial.ResumeGameplayAudio();

        private void HandleWeatherOrIndoorChanged(WeatherPreset weather, bool isIndoors)
        {
            _library.SetAmbientWeatherLoop(weather, isIndoors);
            if (_ambiencePlayer != null && GodotObject.IsInstanceValid(_ambiencePlayer))
                _ambiencePlayer.VolumeDb = isIndoors ? -24f : -18f;
        }

        private static void StopAndReleasePlayer(AudioStreamPlayer p)
        {
            if (p == null || !GodotObject.IsInstanceValid(p)) return;
            if (p.Playing) p.Stop();
            p.Stream = null;
        }

        public void ApplySettings(GodotSettingsState settings)
        {
            if (settings == null) return;
            GodotAudioDriverGuard.SetBusLinearVolumeSafe("Master", settings.MasterVolume);
            GodotAudioDriverGuard.SetBusLinearVolumeSafe("SFX", settings.SfxVolume);
            GodotAudioDriverGuard.SetBusLinearVolumeSafe("Ambience", settings.MusicVolume * AmbienceMasterScaleLinear);
            GodotAudioDriverGuard.SetBusLinearVolumeSafe("UI", Math.Clamp(settings.SfxVolume * 0.9f, 0f, 1f));
        }

        public bool PlayCue(string cueName)
        {
            if (_root == null || string.IsNullOrWhiteSpace(cueName)) return false;
            var key = cueName.Trim().ToLowerInvariant();
            if (!_cues.TryGetValue(key, out var stream)) return false;

            if (_isDummyDriver)
            {
                _dummySuppressed2DPlays++;
            }
            else if (key == "rain_bed")
            {
                if (_ambiencePlayer != null && GodotObject.IsInstanceValid(_ambiencePlayer))
                {
                    _ambiencePlayer.Stream = stream;
                    if (!_ambiencePlayer.Playing) _ambiencePlayer.Play();
                }
            }
            else if (key == "ui_click")
            {
                var p = _uiPool[_uiCursor];
                _uiCursor = (_uiCursor + 1) % UiPoolSize;
                if (p != null && GodotObject.IsInstanceValid(p)) { p.Stream = stream; p.Play(); }
            }
            else
            {
                var p = _sfxPool[_sfxCursor];
                _sfxCursor = (_sfxCursor + 1) % SfxPoolSize;
                if (p != null && GodotObject.IsInstanceValid(p)) { p.Stream = stream; p.Play(); }
            }

            _playedCueCount++;
            _lastCueName = key;
            return true;
        }

        public bool PlaySpatialCue(string cueName, Vector3 worldPos, float pitchScale = 1.0f)
        {
            if (_root == null || string.IsNullOrWhiteSpace(cueName)) return false;
            var key = cueName.Trim().ToLowerInvariant();

            // Route spatial cues through the unified <=12-voice spatial pool (with real 10,275-clip
            // resolution, indoor/outdoor weapon reflections & tails, and Dummy-driver silence guard).
            if (!_spatial.PlaySpatialCue(key, worldPos, pitchScale))
                return PlayCue(key);

            _playedCueCount++;
            _lastCueName = key;
            return true;
        }

        public object BuildStatusDto()
        {
            var buses = new List<object>(RequiredBuses.Length);
            for (var i = 0; i < RequiredBuses.Length; i++)
            {
                var name = RequiredBuses[i];
                var valid = GodotAudioDriverGuard.TryGetValidBusIndex(name, out var idx);
                buses.Add(new
                {
                    name,
                    index = valid ? idx : -1,
                    muted = valid && AudioServer.IsBusMute(idx),
                    volumeDb = valid ? Math.Round(AudioServer.GetBusVolumeDb(idx), 2) : -80.0
                });
            }

            return new
            {
                ok = true,
                audioBusesReady = BusesReady,
                driver = GodotAudioDriverGuard.SafeGetDriverName(),
                dummyDriverSafe = true,
                isDummyDriver = _isDummyDriver,
                busCount = AudioServer.BusCount,
                buses,
                registeredCues = RegisteredCueCount,
                playedSfxCount = _playedCueCount,
                lastCue = _lastCueName,
                spatialPlayers = _spatial.SpatialPlayerCount,
                spatialPoolCap = GodotSpatialAudio3D.SpatialPoolCap,
                activeSpatialVoices = _spatial.VoicePool.ActiveVoiceCount,
                peakSpatialVoices = _spatial.VoicePool.PeakConcurrentVoices,
                playedSpatialCount = _spatial.PlayedSpatialCount,
                footstepSurfaces = GodotFootstepAcoustics.SurfaceCount,
                lastFootstepSurface = _spatial.LastFootstepSurface.ToString(),
                activeWeatherAmbience = _spatial.ActiveWeatherAmbience,
                weatherAcousticMode = _spatial.ActiveWeatherAcousticMode,
                lastWeaponAcousticMode = _spatial.Acoustics.LastWeaponAcousticMode,
                soundscapeMood = _spatial.Director.CurrentMoodName,
                hordeSwellActive = _spatial.HordeSwellActive,
                engineActive = _spatial.EngineActive,
                enginePitchScale = Math.Round(_spatial.EnginePitchScale, 2),
                realClipBanks = _library.Catalog?.Banks.Count ?? 0,
                realClipTotal = _library.Catalog?.TotalClips ?? 0,
                realClipCached = _library.Catalog?.FromCache ?? false,
                semanticCueMappings = GodotAudioSemanticCatalog.SemanticMappingCount,
                isIndoors = _spatial.IsIndoors,
                indoorMuffleDb = Math.Round(_spatial.IndoorMuffleDb, 2)
            };
        }

        private AudioStreamPlayer CreatePlayer(string name, string bus, float volumeDb)
        {
            var player = new AudioStreamPlayer { Name = name, Bus = bus, VolumeDb = volumeDb };
            _root.AddChild(player);
            return player;
        }

        private static void EnsureAudioBuses()
        {
            GodotAudioDriverGuard.EnsureBusSafe("SFX", "Master");
            GodotAudioDriverGuard.EnsureBusSafe("Ambience", "Master");
            GodotAudioDriverGuard.SetBusLinearVolumeSafe("Ambience", AmbienceMasterScaleLinear);
            GodotAudioDriverGuard.EnsureBusSafe("UI", "Master");
        }

        private void SynthesizeAllCues(bool dummyMinimal)
        {
            if (dummyMinimal)
            {
                var stub = GodotAudioSemanticCatalog.BuildMinimalDummyStub();
                string[] keys =
                {
                    "melee_hit", "gunshot", "build_place", "craft_done", "loot_open",
                    "fire_extinguish", "ui_click", "wanted_alert", "engine_hum", "hoof_step", "rain_bed"
                };
                for (var i = 0; i < keys.Length; i++) _cues[keys[i]] = stub;
                GodotAudioSemanticCatalog.RegisterExtendedProceduralCues(_cues, dummyMinimal: true);
                return;
            }

            _cues["melee_hit"] = BuildToneSweep(0.14f, 150f, 52f, 0.28f, 0.42f, 101);
            _cues["gunshot"] = BuildNoiseBurst(0.18f, 0.85f, 14f, 202);
            _cues["build_place"] = BuildDoubleKnock(0.16f, 210f, 315f, 0.50f);
            _cues["craft_done"] = BuildTwoNoteChime(0.22f, 523.25f, 783.99f, 0.38f);
            _cues["loot_open"] = BuildToneSweep(0.18f, 260f, 440f, 0.14f, 0.34f, 303);
            _cues["fire_extinguish"] = BuildNoiseBurst(0.28f, 0.42f, 6.5f, 404);
            _cues["ui_click"] = BuildToneSweep(0.045f, 920f, 640f, 0.0f, 0.25f, 505);
            _cues["wanted_alert"] = BuildTwoNoteChime(0.30f, 659.25f, 880.0f, 0.40f);
            _cues["engine_hum"] = BuildToneSweep(0.24f, 68f, 92f, 0.18f, 0.26f, 707);
            _cues["hoof_step"] = BuildDoubleKnock(0.14f, 185f, 240f, 0.36f);
            _cues["rain_bed"] = BuildLoopingRainBed(1.0f, 0.12f, 606);
            GodotAudioSemanticCatalog.RegisterExtendedProceduralCues(_cues, dummyMinimal: false);
        }

        private static AudioStreamWav BuildToneSweep(float sec, float f0, float f1, float noiseMix, float gain, int seed)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var phase = 0.0;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                phase += 2.0 * Math.PI * (f0 + (f1 - f0) * t) / SampleRateHz;
                var env = MathF.Exp(-t * 5.2f) * MathF.Min(1f, i / 40f);
                var noise = ((float)rng.NextDouble() * 2f - 1f) * noiseMix;
                WritePcm16(pcm, i, (MathF.Sin((float)phase) * (1f - noiseMix) + noise) * env * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildNoiseBurst(float sec, float gain, float decay, int seed)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var raw = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.55f + raw * 0.45f;
                WritePcm16(pcm, i, (raw * 0.45f + lp * 0.55f) * MathF.Exp(-t * decay) * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildDoubleKnock(float sec, float f1, float f2, float gain)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var half = count / 2;
            var pcm = new byte[count * 2];
            for (var i = 0; i < count; i++)
            {
                var local = i < half ? (float)i / half : (float)(i - half) / Math.Max(1, count - half);
                var freq = i < half ? f1 : f2;
                var s = MathF.Sin(2f * MathF.PI * freq * i / SampleRateHz) * MathF.Exp(-local * 7.5f);
                WritePcm16(pcm, i, s * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildTwoNoteChime(float sec, float f1, float f2, float gain)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var split = count / 2;
            var pcm = new byte[count * 2];
            for (var i = 0; i < count; i++)
            {
                var local = i < split ? (float)i / split : (float)(i - split) / Math.Max(1, count - split);
                var freq = i < split ? f1 : f2;
                var env = MathF.Exp(-local * 3.8f) * MathF.Min(1f, local * 25f);
                var s = MathF.Sin(2f * MathF.PI * freq * i / SampleRateHz) * 0.75f
                      + MathF.Sin(4f * MathF.PI * freq * i / SampleRateHz) * 0.25f;
                WritePcm16(pcm, i, s * env * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildLoopingRainBed(float sec, float gain, int seed)
        {
            var count = Math.Max(256, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var raw = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.86f + raw * 0.14f;
                WritePcm16(pcm, i, lp * gain);
            }
            return WrapWav(pcm, true, count);
        }

        private static void WritePcm16(byte[] dst, int sampleIdx, float val)
        {
            var s = (short)Math.Clamp((int)(val * 32767f), short.MinValue, short.MaxValue);
            var o = sampleIdx * 2;
            dst[o] = (byte)(s & 0xFF);
            dst[o + 1] = (byte)((s >> 8) & 0xFF);
        }

        private static AudioStreamWav WrapWav(byte[] pcm, bool loop, int sampleCount) => new()
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRateHz, Stereo = false,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopBegin = 0, LoopEnd = loop ? sampleCount : 0, Data = pcm
        };
    }
}
