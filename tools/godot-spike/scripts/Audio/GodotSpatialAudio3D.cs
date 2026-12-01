// GodotSpatialAudio3D.cs — Native Godot 4.7 spatial 3D soundscape companion wired into
// GodotAudioBridge and its 4-bus AudioServer mixer (Master, SFX, Ambience, UI):
// - 8 pooled AudioStreamPlayer3D emitters with per-cue distance/rolloff/filter attenuation
// - Weather-driven PCM16 pink-noise ambient loop with smooth -6 dB indoor cutaway muffling
// - Live 3D vehicle engine RPM hum (0.75x -> 2.10x pitch scaling with speedKmh)
// - Footstep cadence & nearby zombie groan ambience, zero-GC Update & leak-free Shutdown.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotSpatialAudio3D
    {
        private const int SampleRateHz = 22050;
        private const int SpatialPoolSize = 8;
        private const float DefaultMaxSpatialDistanceM = 48f;
        private const float MinEnginePitch = 0.75f;
        private const float MaxEnginePitch = 2.10f;
        public const float IndoorWeatherMuffleDb = -6.0f;

        private readonly Dictionary<string, AudioStreamWav> _cues = new(StringComparer.OrdinalIgnoreCase);
        private readonly AudioStreamPlayer3D[] _pool = new AudioStreamPlayer3D[SpatialPoolSize];

        private ZomberaMain _mainHost;
        private Node3D _root;
        private AudioStreamPlayer _weatherPlayer;
        private AudioStreamPlayer3D _enginePlayer;
        private AudioStreamWav _weatherLoop;
        private AudioStreamWav _engineLoop;

        private bool _isHeadless;
        private bool _engineActive;
        private bool _footstepParity;
        private bool _isIndoors;
        private int _poolCursor;
        private int _playedSpatialCount;
        private string _activeWeatherAmbience = "clear_breeze";
        private float _weatherVolumeDb = -26.0f;
        private float _indoorMuffleDb;
        private float _weatherPitch = 0.85f;
        private float _enginePitchScale = MinEnginePitch;
        private float _engineVolumeDb = -15.0f;
        private float _footstepAccum;
        private float _groanAccum = 2.5f;

        public int SpatialPlayerCount => _root == null ? 0 : SpatialPoolSize + 1;
        public int PlayedSpatialCount => _playedSpatialCount;
        public int RegisteredCueCount => _cues.Count;
        public string ActiveWeatherAmbience => _activeWeatherAmbience;
        public bool EngineActive => _engineActive;
        public float EnginePitchScale => _enginePitchScale;
        public bool IsIndoors => _isIndoors;
        public float IndoorMuffleDb => _indoorMuffleDb;
        public float EffectiveWeatherVolumeDb => _weatherVolumeDb + _indoorMuffleDb;

        public event Action<WeatherPreset, bool> OnWeatherOrIndoorChanged;
        private WeatherPreset _lastNotifiedWeather = (WeatherPreset)255;
        private bool _lastNotifiedIndoors;

        public void Initialize(Node parent, ZomberaMain mainHost = null)
        {
            if (parent == null || _root != null) return;
            _mainHost = mainHost ?? parent.GetParent() as ZomberaMain;
            _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

            SynthesizeSpatialCues();

            _root = new Node3D { Name = "GodotSpatialAudio3D" };
            parent.AddChild(_root);

            for (var i = 0; i < SpatialPoolSize; i++)
                _pool[i] = CreateSpatialPlayer($"SpatialSfx3D_{i}", "SFX", -3.0f, 4.8f);

            _enginePlayer = CreateSpatialPlayer("VehicleEngine3D", "SFX", -14.0f, 6.5f);
            _enginePlayer.MaxDistance = 68f;
            _enginePlayer.AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance;

            _weatherPlayer = new AudioStreamPlayer
            {
                Name = "WeatherAmbienceLoop",
                Bus = "Ambience",
                VolumeDb = _weatherVolumeDb,
                PitchScale = _weatherPitch
            };
            _root.AddChild(_weatherPlayer);

            if (!_isHeadless && _weatherLoop != null)
            {
                _weatherPlayer.Stream = _weatherLoop;
                _weatherPlayer.Play();
            }
        }

        public void Shutdown()
        {
            StopAndRelease2D(_weatherPlayer);
            StopAndRelease3D(_enginePlayer);
            for (var i = 0; i < SpatialPoolSize; i++) StopAndRelease3D(_pool[i]);
            _cues.Clear();
            _weatherLoop = null;
            _engineLoop = null;
            _engineActive = false;
            _enginePitchScale = MinEnginePitch;
            _isIndoors = false;
            _indoorMuffleDb = 0f;
        }

        public void SetIndoorState(bool isIndoors) => _isIndoors = isIndoors;

        public bool PlaySpatialCue(string cueName, Vector3 worldPos, float pitchScale = 1.0f)
        {
            if (_root == null || string.IsNullOrWhiteSpace(cueName)) return false;
            var key = cueName.Trim().ToLowerInvariant();
            if (!_cues.TryGetValue(key, out var stream)) return false;

            var player = _pool[_poolCursor];
            _poolCursor = (_poolCursor + 1) % SpatialPoolSize;
            if (player == null || !GodotObject.IsInstanceValid(player)) return false;

            var prof = GodotAudioSemanticCatalog.GetSpatialProfile(key);
            player.GlobalPosition = worldPos;
            player.MaxDistance = prof.MaxDistanceM;
            player.UnitSize = prof.UnitSizeM;
            player.AttenuationModel = prof.AttenuationModel;
            player.AttenuationFilterCutoffHz = _isIndoors ? MathF.Min(prof.CutoffHz, 2600f) : prof.CutoffHz;
            player.VolumeDb = prof.BaseVolumeDb + (_isIndoors ? -2.0f : 0f);
            player.PitchScale = Math.Clamp(pitchScale, 0.5f, 2.0f);
            player.Stream = stream;
            if (!_isHeadless) player.Play();

            _playedSpatialCount++;
            return true;
        }

        public void UpdateWeather(WeatherPreset weather, float dt)
        {
            var (label, targetDb, targetPitch) = weather switch
            {
                WeatherPreset.Storm => ("storm_downpour", -11.0f, 1.20f),
                WeatherPreset.Overcast => ("overcast_drizzle", -18.5f, 1.00f),
                _ => ("clear_breeze", -26.0f, 0.85f)
            };

            _activeWeatherAmbience = label;
            var blend = dt > 0f ? 1f - MathF.Exp(-2.5f * Math.Clamp(dt, 0.001f, 0.5f)) : 1f;
            var muffleBlend = dt > 0f ? 1f - MathF.Exp(-5.5f * Math.Clamp(dt, 0.001f, 0.5f)) : 1f;
            var targetMuffle = _isIndoors ? IndoorWeatherMuffleDb : 0f;
            var shelteredPitch = _isIndoors ? targetPitch * 0.94f : targetPitch;

            _weatherVolumeDb += (targetDb - _weatherVolumeDb) * blend;
            _indoorMuffleDb += (targetMuffle - _indoorMuffleDb) * muffleBlend;
            _weatherPitch += (shelteredPitch - _weatherPitch) * blend;

            if (weather != _lastNotifiedWeather || _isIndoors != _lastNotifiedIndoors)
            {
                _lastNotifiedWeather = weather;
                _lastNotifiedIndoors = _isIndoors;
                OnWeatherOrIndoorChanged?.Invoke(weather, _isIndoors);
            }

            if (_weatherPlayer == null || !GodotObject.IsInstanceValid(_weatherPlayer)) return;
            _weatherPlayer.VolumeDb = _weatherVolumeDb + _indoorMuffleDb;
            _weatherPlayer.PitchScale = _weatherPitch;
            if (!_isHeadless && !_weatherPlayer.Playing && _weatherLoop != null)
            {
                _weatherPlayer.Stream = _weatherLoop;
                _weatherPlayer.Play();
            }
        }

        public void UpdateEngine(bool vehicleActive, bool isHorse, Vector3 worldPos, float speedKmh, float dt)
        {
            if (_enginePlayer == null || !GodotObject.IsInstanceValid(_enginePlayer)) return;
            var shouldRun = vehicleActive && !isHorse;
            if (!shouldRun)
            {
                if (_enginePlayer.Playing) _enginePlayer.Stop();
                _engineActive = false;
                _enginePitchScale = MinEnginePitch;
                return;
            }

            var normSpeed = Math.Clamp(MathF.Abs(speedKmh) / 72.0f, 0f, 1f);
            var targetPitch = Math.Clamp(MinEnginePitch + normSpeed * (MaxEnginePitch - MinEnginePitch), MinEnginePitch, MaxEnginePitch);
            var targetDb = -14.5f + normSpeed * 9.5f;
            var blend = dt > 0f ? 1f - MathF.Exp(-8.0f * Math.Clamp(dt, 0.01f, 0.5f)) : 1f;

            _enginePitchScale = _engineActive
                ? _enginePitchScale + (targetPitch - _enginePitchScale) * blend
                : targetPitch;
            _engineVolumeDb += (targetDb - _engineVolumeDb) * blend;
            _engineActive = true;

            _enginePlayer.GlobalPosition = worldPos + new Vector3(0f, 0.9f, 0f);
            _enginePlayer.PitchScale = _enginePitchScale;
            _enginePlayer.VolumeDb = _engineVolumeDb;
            if (!_isHeadless && !_enginePlayer.Playing && _engineLoop != null)
            {
                _enginePlayer.Stream = _engineLoop;
                _enginePlayer.Play();
            }
        }

        public void UpdateWorldSoundscape(
            GameSimFrame frame,
            Vector3 anchorPos,
            WeatherPreset weather,
            GodotMountedDrivingController drive,
            float dt)
        {
            if (_root == null || dt <= 0f) return;
            var cutawayIdx = _mainHost?.Subsystems?.InteriorSystem?.ActiveCutawayBuildingIndex ?? -1;
            _isIndoors = cutawayIdx >= 0;
            UpdateWeather(weather, dt);

            var driving = drive != null && drive.IsActive;
            UpdateEngine(driving, drive != null && drive.IsHorse, driving ? drive.Position : anchorPos, driving ? drive.SpeedKmh : 0f, dt);

            if (!driving) TickFootsteps(frame?.Player, anchorPos, dt);
            TickNearbyZombieGroan(frame?.Zombies, anchorPos, dt);
        }

        private void TickFootsteps(GameSimPlayerDto player, Vector3 anchorPos, float dt)
        {
            if (player == null || !player.Moving || player.Speed < 0.35f)
            {
                _footstepAccum = 0f;
                return;
            }

            var cadence = Math.Clamp(0.56f - player.Speed * 0.052f, 0.24f, 0.54f);
            _footstepAccum += dt;
            if (_footstepAccum < cadence) return;

            _footstepAccum = 0f;
            _footstepParity = !_footstepParity;
            PlaySpatialCue("footstep", anchorPos, _footstepParity ? 0.94f : 1.07f);
        }

        private void TickNearbyZombieGroan(List<GameSimZombieDto> zombies, Vector3 anchorPos, float dt)
        {
            if (zombies == null || zombies.Count == 0) return;
            _groanAccum -= dt;
            if (_groanAccum > 0f) return;
            _groanAccum = 4.2f;

            var bestDistSq = 40f * 40f;
            GameSimZombieDto nearest = null;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                var dx = z.X - anchorPos.X;
                var dz = z.Z - anchorPos.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq < bestDistSq) { bestDistSq = dSq; nearest = z; }
            }
            if (nearest != null)
                PlaySpatialCue("zombie_groan", new Vector3(nearest.X, anchorPos.Y + 1.4f, nearest.Z), 0.92f + (nearest.Id % 5) * 0.04f);
        }

        private AudioStreamPlayer3D CreateSpatialPlayer(string name, string bus, float volumeDb, float unitSize)
        {
            var p = new AudioStreamPlayer3D
            {
                Name = name,
                Bus = bus,
                VolumeDb = volumeDb,
                UnitSize = unitSize,
                MaxDistance = DefaultMaxSpatialDistanceM,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance,
                AttenuationFilterCutoffHz = 5200f,
                AttenuationFilterDb = -18f
            };
            _root.AddChild(p);
            return p;
        }

        private static void StopAndRelease2D(AudioStreamPlayer p)
        {
            if (p == null || !GodotObject.IsInstanceValid(p)) return;
            if (p.Playing) p.Stop();
            p.Stream = null;
        }

        private static void StopAndRelease3D(AudioStreamPlayer3D p)
        {
            if (p == null || !GodotObject.IsInstanceValid(p)) return;
            if (p.Playing) p.Stop();
            p.Stream = null;
        }

        private void SynthesizeSpatialCues()
        {
            _cues["melee_hit"] = BuildImpactSweep(0.15f, 165f, 48f, 0.34f, 0.48f, 801);
            _cues["gunshot"] = BuildTransientNoise(0.20f, 0.88f, 13.5f, 802);
            _cues["footstep"] = BuildImpactSweep(0.085f, 118f, 54f, 0.45f, 0.30f, 803);
            _cues["zombie_groan"] = BuildZombieGroan(0.62f, 0.34f, 804);
            _cues["build_place"] = BuildImpactSweep(0.16f, 240f, 145f, 0.22f, 0.44f, 805);
            _cues["loot_open"] = BuildImpactSweep(0.18f, 280f, 460f, 0.14f, 0.32f, 806);
            _cues["fire_extinguish"] = BuildTransientNoise(0.28f, 0.42f, 6.5f, 807);
            _cues["hoof_step"] = BuildImpactSweep(0.12f, 200f, 95f, 0.30f, 0.36f, 808);
            GodotAudioSemanticCatalog.RegisterExtendedProceduralCues(_cues);
            _weatherLoop = BuildPinkNoiseLoop(1.6f, 0.22f, 901);
            _engineLoop = BuildEngineHumLoop(1.0f, 0.28f, 902);
        }

        private static AudioStreamWav BuildImpactSweep(float sec, float f0, float f1, float noiseMix, float gain, int seed)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var phase = 0.0;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                phase += 2.0 * Math.PI * (f0 + (f1 - f0) * t) / SampleRateHz;
                var env = MathF.Exp(-t * 5.6f) * MathF.Min(1f, i / 32f);
                var noise = ((float)rng.NextDouble() * 2f - 1f) * noiseMix;
                WritePcm16(pcm, i, (MathF.Sin((float)phase) * (1f - noiseMix) + noise) * env * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildTransientNoise(float sec, float gain, float decay, int seed)
        {
            var count = Math.Max(64, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var raw = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.52f + raw * 0.48f;
                WritePcm16(pcm, i, (raw * 0.45f + lp * 0.55f) * MathF.Exp(-t * decay) * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildZombieGroan(float sec, float gain, int seed)
        {
            var count = Math.Max(128, (int)(SampleRateHz * sec));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var phase = 0.0;
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var f0 = 96f - 28f * t + MathF.Sin(t * 22f) * 5.5f;
                phase += 2.0 * Math.PI * f0 / SampleRateHz;
                var rasp = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.78f + rasp * 0.22f;
                var vocal = MathF.Sin((float)phase) * 0.58f + MathF.Sin((float)phase * 2.02f) * 0.28f + lp * 0.35f;
                var env = MathF.Sin(MathF.PI * t) * MathF.Exp(-t * 1.1f);
                WritePcm16(pcm, i, vocal * env * gain);
            }
            return WrapWav(pcm, false, count);
        }

        private static AudioStreamWav BuildPinkNoiseLoop(float sec, float gain, int seed)
        {
            var count = Math.Max(512, (int)(SampleRateHz * sec));
            var raw = new float[count];
            var rng = new Random(seed);
            float b0 = 0f, b1 = 0f, b2 = 0f;
            for (var i = 0; i < count; i++)
            {
                var white = (float)rng.NextDouble() * 2f - 1f;
                b0 = 0.99765f * b0 + white * 0.0990460f;
                b1 = 0.96300f * b1 + white * 0.2965164f;
                b2 = 0.57000f * b2 + white * 1.0526913f;
                raw[i] = (b0 + b1 + b2 + white * 0.1848f) * 0.18f;
            }

            var fade = Math.Min(1024, count / 8);
            var pcm = new byte[count * 2];
            for (var i = 0; i < count; i++)
            {
                var sample = raw[i];
                if (i < fade) { var w = (float)i / fade; sample = sample * w + raw[count - fade + i] * (1f - w); }
                WritePcm16(pcm, i, sample * gain);
            }
            return WrapWav(pcm, true, count);
        }

        private static AudioStreamWav BuildEngineHumLoop(float sec, float gain, int seed)
        {
            var cycles = Math.Max(24, (int)MathF.Round(58f * sec));
            var count = Math.Max(512, (int)(SampleRateHz * (cycles / 58f)));
            var pcm = new byte[count * 2];
            var rng = new Random(seed);
            var lp = 0f;
            for (var i = 0; i < count; i++)
            {
                var p = 2f * MathF.PI * cycles * i / count;
                var grit = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.85f + grit * 0.15f;
                var val = MathF.Sin(p) * 0.52f + MathF.Sin(p * 2f) * 0.28f + MathF.Sin(p * 3f) * 0.14f + lp * 0.18f;
                WritePcm16(pcm, i, val * gain);
            }
            return WrapWav(pcm, true, count);
        }

        private static void WritePcm16(byte[] dst, int idx, float val)
        {
            var s = (short)Math.Clamp((int)(val * 32767f), short.MinValue, short.MaxValue);
            var o = idx * 2;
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
