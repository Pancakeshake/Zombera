// GodotAudioBridge.cs — Native Godot 4.7 AudioServer bus manager (Master, SFX, Ambience, UI)
// and zero-asset procedural PCM16 AudioStreamWav cue synthesizer for core survival SFX & ambience.
// Fully safe under --headless (Dummy audio driver) and D3D12 GPU with 0 runtime warnings.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotAudioBridge
    {
        private const int SampleRateHz = 22050;
        private const int SfxPoolSize = 6;
        private const int UiPoolSize = 2;

        private static readonly string[] RequiredBuses = { "Master", "SFX", "Ambience", "UI" };

        private readonly Dictionary<string, AudioStreamWav> _cues = new(StringComparer.OrdinalIgnoreCase);
        private readonly AudioStreamPlayer[] _sfxPool = new AudioStreamPlayer[SfxPoolSize];
        private readonly AudioStreamPlayer[] _uiPool = new AudioStreamPlayer[UiPoolSize];
        private readonly GodotSpatialAudio3D _spatial = new();
        private readonly GodotSoundLibraryRouter _library = new();
        // Real G47-indexed clips (LRU disk cache) replace a procedural cue when the mapped bank has files on disk; procedural is the headless/missing fallback.
        private static readonly Dictionary<string, string> CueBank = new(StringComparer.OrdinalIgnoreCase)
        {
            ["gunshot"] = "Gun.Pistol", ["pistol_shot"] = "Gun.Pistol", ["rifle_shot"] = "Gun.Pistol",
            ["shotgun_shot"] = "Gun.Shotgun", ["sniper_shot"] = "Gun.Suppressed",
            ["melee_hit"] = "Melee.Hit", ["melee_swing"] = "Melee.Swing",
            ["footstep"] = "Footstep.Concrete", ["zombie_groan"] = "Zombie.Groan",
            ["door_open"] = "Door.Open", ["door_close"] = "Door.Close",
            ["break_place"] = "Build.Place", ["build_place"] = "Build.Place",
            ["loot_open"] = "Loot.Pickup", ["fire_extinguish"] = "Fire.Loop",
            ["engine_hum"] = "Vehicle.Engine", ["ui_click"] = "Ui.Click",
            ["wanted_alert"] = "Ui.Alert", ["rain_bed"] = "Ambience.Rain",
        };

        private Node _root;
        private AudioStreamPlayer _ambiencePlayer;
        private int _sfxCursor, _uiCursor, _playedCueCount;
        private string _lastCueName = "none";

        public GodotSpatialAudio3D Spatial3D => _spatial;
        public int PlayedCueCount => _playedCueCount;
        public string LastCueName => _lastCueName;
        public int RegisteredCueCount => _cues.Count + _spatial.RegisteredCueCount;

        public bool BusesReady
        {
            get
            {
                for (var i = 0; i < RequiredBuses.Length; i++)
                    if (AudioServer.GetBusIndex(RequiredBuses[i]) < 0) return false;
                return true;
            }
        }

        public void Initialize(Node parent)
        {
            if (parent == null || _root != null) return;

            EnsureAudioBuses();
            SynthesizeAllCues();

            _root = new Node { Name = "GodotAudioBridge" };
            _root.TreeExiting += Shutdown;
            parent.AddChild(_root);

            for (var i = 0; i < SfxPoolSize; i++)
                _sfxPool[i] = CreatePlayer($"SfxPlayer_{i}", "SFX", -4f);
            for (var i = 0; i < UiPoolSize; i++)
                _uiPool[i] = CreatePlayer($"UiPlayer_{i}", "UI", -6f);

            _ambiencePlayer = CreatePlayer("AmbienceRainPlayer", "Ambience", -18f);
            _spatial.Initialize(_root);
            _library.Initialize(_root);
        }

        public void Shutdown()
        {
            _spatial.Shutdown();
            _library.Shutdown();
            StopAndReleasePlayer(_ambiencePlayer);
            for (var i = 0; i < SfxPoolSize; i++) StopAndReleasePlayer(_sfxPool[i]);
            for (var i = 0; i < UiPoolSize; i++) StopAndReleasePlayer(_uiPool[i]);
            _cues.Clear();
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
            SetBusLinearVolume("Master", settings.MasterVolume);
            SetBusLinearVolume("SFX", settings.SfxVolume);
            SetBusLinearVolume("Ambience", settings.MusicVolume);
            SetBusLinearVolume("UI", Math.Clamp(settings.SfxVolume * 0.9f, 0f, 1f));
        }

        public bool PlayCue(string cueName)
        {
            if (_root == null || string.IsNullOrWhiteSpace(cueName)) return false;
            var key = cueName.Trim().ToLowerInvariant();
            if (!_cues.TryGetValue(key, out var stream)) return false;

            if (key == "rain_bed")
            {
                if (_ambiencePlayer != null)
                {
                    _ambiencePlayer.Stream = stream;
                    if (!_ambiencePlayer.Playing) _ambiencePlayer.Play();
                }
            }
            else if (key == "ui_click")
            {
                var p = _uiPool[_uiCursor];
                _uiCursor = (_uiCursor + 1) % UiPoolSize;
                if (p != null) { p.Stream = stream; p.Play(); }
            }
            else
            {
                var p = _sfxPool[_sfxCursor];
                _sfxCursor = (_sfxCursor + 1) % SfxPoolSize;
                if (p != null) { p.Stream = stream; p.Play(); }
            }

            _playedCueCount++;
            _lastCueName = key;
            return true;
        }

        public bool PlaySpatialCue(string cueName, Vector3 worldPos, float pitchScale = 1.0f)
        {
            if (_root == null || string.IsNullOrWhiteSpace(cueName)) return false;
            var key = cueName.Trim().ToLowerInvariant();
            if (!TryPlayRealClip(key, worldPos) && !_spatial.PlaySpatialCue(key, worldPos, pitchScale))
                return PlayCue(key);

            _playedCueCount++;
            _lastCueName = key;
            return true;
        }

        // Plays a real indexed clip through the G47 router when the mapped bank has files; returns false (procedural fallback) when headless, unmapped, or the bank is empty.
        private bool TryPlayRealClip(string key, Vector3 worldPos)
        {
            var cat = _library.Catalog;
            if (cat == null || !CueBank.TryGetValue(key, out var bank)) return false;
            var clips = cat.Clips(bank);
            if (clips == null || clips.Count == 0) return false;
            _library.PlaySfx(bank, worldPos);
            return true;
        }

        public object BuildStatusDto()
        {
            var buses = new List<object>(RequiredBuses.Length);
            for (var i = 0; i < RequiredBuses.Length; i++)
            {
                var name = RequiredBuses[i];
                var idx = AudioServer.GetBusIndex(name);
                buses.Add(new
                {
                    name,
                    index = idx,
                    muted = idx >= 0 && AudioServer.IsBusMute(idx),
                    volumeDb = idx >= 0 ? Math.Round(AudioServer.GetBusVolumeDb(idx), 2) : -80.0
                });
            }

            return new
            {
                ok = true,
                audioBusesReady = BusesReady,
                driver = AudioServer.GetDriverName(),
                busCount = AudioServer.BusCount,
                buses,
                registeredCues = RegisteredCueCount,
                playedSfxCount = _playedCueCount,
                lastCue = _lastCueName,
                spatialPlayers = _spatial.SpatialPlayerCount,
                playedSpatialCount = _spatial.PlayedSpatialCount,
                activeWeatherAmbience = _spatial.ActiveWeatherAmbience,
                engineActive = _spatial.EngineActive,
                enginePitchScale = Math.Round(_spatial.EnginePitchScale, 2),
                realClipBanks = _library.Catalog?.Banks.Count ?? 0,
                realClipTotal = _library.Catalog?.TotalClips ?? 0,
                realClipCached = _library.Catalog?.FromCache ?? false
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
            EnsureBus("SFX", "Master");
            EnsureBus("Ambience", "Master");
            EnsureBus("UI", "Master");
        }

        private static void EnsureBus(string busName, string sendTo)
        {
            var idx = AudioServer.GetBusIndex(busName);
            if (idx < 0)
            {
                idx = AudioServer.BusCount;
                AudioServer.AddBus(idx);
                AudioServer.SetBusName(idx, busName);
            }
            if (idx > 0) AudioServer.SetBusSend(idx, sendTo);
        }

        private static void SetBusLinearVolume(string busName, float linear01)
        {
            var idx = AudioServer.GetBusIndex(busName);
            if (idx < 0) return;
            var muted = linear01 <= 0.01f;
            AudioServer.SetBusMute(idx, muted);
            AudioServer.SetBusVolumeDb(idx, muted ? -80f : Mathf.LinearToDb(Math.Clamp(linear01, 0.01f, 1.0f)));
        }

        private void SynthesizeAllCues()
        {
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
                var freq = f0 + (f1 - f0) * t;
                phase += 2.0 * Math.PI * freq / SampleRateHz;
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
                var env = MathF.Exp(-t * decay);
                WritePcm16(pcm, i, (raw * 0.45f + lp * 0.55f) * env * gain);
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
                var env = MathF.Exp(-local * 7.5f);
                var s = MathF.Sin(2f * MathF.PI * freq * i / SampleRateHz);
                WritePcm16(pcm, i, s * env * gain);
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
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRateHz,
            Stereo = false,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopBegin = 0,
            LoopEnd = loop ? sampleCount : 0,
            Data = pcm
        };
    }
}
