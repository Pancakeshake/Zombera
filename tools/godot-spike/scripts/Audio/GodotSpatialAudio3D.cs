// GodotSpatialAudio3D.cs — Lane L18 spatial 3D soundscape companion wired into GodotAudioBridge:
// - Strict <= 12 concurrent AudioStreamPlayer3D pool with priority/distance voice stealing & cooldowns
// - 5-surface non-repeating footsteps (Asphalt, Grass/Dirt, Wood/Interior, Wet/Puddle, Gravel) + crouch/walk/sprint jitter (0.93-1.07)
// - Directional 3D zombie groans & 24+ horde swell chorus (anti-clipping headroom cap)
// - Indoor vs outdoor weapon acoustics (crisp reflection vs open-air crack+tail) & rain-on-roof vs exterior street rain
// - Smooth 4-mood Tension Music / Ambient Bed Director (CalmDay, EerieNight, OutbreakAlert, CombatTension)
// - 100% zero-Play, zero-warning, zero-CPU-waste Dummy-driver compatibility.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSpatialAudio3D
    {
        public const int SpatialPoolCap = GodotSpatialVoicePool.MaxVoices;
        public const float IndoorWeatherMuffleDb = -6.0f;
        private const int SampleRateHz = 22050;
        private const float MinEnginePitch = 0.75f;
        private const float MaxEnginePitch = 2.10f;
        private const float SilentBedDb = -60.0f;

        private readonly Dictionary<string, AudioStreamWav> _cues = new(StringComparer.OrdinalIgnoreCase);
        private readonly GodotSpatialVoicePool _voicePool = new();
        private readonly GodotIndoorAcousticsController _acoustics = new();
        private readonly GodotSoundscapeDirector _director = new();
        private readonly Action<PendingAcousticTail> _onTailReady;

        private ZomberaMain _mainHost;
        private GodotSoundLibraryRouter _library;
        private Node3D _root;
        private AudioStreamPlayer _weatherExteriorPlayer;
        private AudioStreamPlayer _weatherInteriorRoofPlayer;
        private AudioStreamPlayer _hordeSwellPlayer;
        private AudioStreamPlayer3D _enginePlayer;
        private AudioStreamWav _weatherExteriorLoop;
        private AudioStreamWav _weatherInteriorRoofLoop;
        private AudioStreamWav _hordeSwellLoop;
        private AudioStreamWav _engineLoop;

        private bool _isDummyDriver;
        private bool _engineActive;
        private bool _isIndoors;
        private uint _rngState = 0x51A7F00Du;
        private Vector3 _listenerPos;
        private WeatherPreset _currentWeather = WeatherPreset.Clear;
        private string _activeWeatherAmbience = "clear_breeze";
        private string _weatherAcousticMode = "open_air_calm";
        private FootstepSurface _lastFootstepSurface = FootstepSurface.Asphalt;
        private FootstepGait _lastFootstepGait = FootstepGait.Walk;
        private float _weatherVolumeDb = -26.0f;
        private float _indoorMuffleDb;
        private float _interiorRoofRainDb = SilentBedDb;
        private float _weatherPitch = 0.85f;
        private float _hordeSwellDb = SilentBedDb;
        private float _enginePitchScale = MinEnginePitch;
        private float _engineVolumeDb = -15.0f;
        private float _footstepAccum;
        private float _groanAccum = 1.6f;
        private int _nearbyZombieCount;

        public GodotSpatialAudio3D() => _onTailReady = DispatchPendingAcousticTail;

        public GodotSpatialVoicePool VoicePool => _voicePool;
        public GodotIndoorAcousticsController Acoustics => _acoustics;
        public GodotSoundscapeDirector Director => _director;
        public int SpatialPlayerCount => _voicePool.PlayerCount;
        public int PlayedSpatialCount => _voicePool.PlayedCount;
        public int RegisteredCueCount => _cues.Count;
        public string ActiveWeatherAmbience => _activeWeatherAmbience;
        public string ActiveWeatherAcousticMode => _weatherAcousticMode;
        public FootstepSurface LastFootstepSurface => _lastFootstepSurface;
        public FootstepGait LastFootstepGait => _lastFootstepGait;
        public bool EngineActive => _engineActive;
        public float EnginePitchScale => _enginePitchScale;
        public bool IsIndoors => _isIndoors;
        public bool IsDummyDriver => _isDummyDriver;
        public float IndoorMuffleDb => _indoorMuffleDb;
        public float InteriorRoofRainDb => _interiorRoofRainDb;
        public float EffectiveWeatherVolumeDb => _weatherVolumeDb + _indoorMuffleDb;
        public float HordeSwellDb => _hordeSwellDb;
        public bool HordeSwellActive => _nearbyZombieCount >= 6 && _hordeSwellDb > -52f;
        public int NearbyZombieCount => _nearbyZombieCount;

        public event Action<WeatherPreset, bool> OnWeatherOrIndoorChanged;
        private WeatherPreset _lastNotifiedWeather = (WeatherPreset)255;
        private bool _lastNotifiedIndoors;

        public void BindLibrary(GodotSoundLibraryRouter library)
        {
            _library = library;
            if (!_isDummyDriver && library != null)
                _director.BindRealAmbienceFromLibrary(library);
        }

        public void Initialize(Node parent, ZomberaMain mainHost = null, bool forceDummyForTest = false)
        {
            if (parent == null || _root != null) return;
            _mainHost = mainHost ?? parent.GetParent() as ZomberaMain;
            _isDummyDriver = forceDummyForTest || GodotAudioDriverGuard.DetectDummyOrHeadless();

            SynthesizeSpatialCues(_isDummyDriver);

            _root = new Node3D { Name = "GodotSpatialAudio3D" };
            parent.AddChild(_root);

            _voicePool.Initialize(_root, _isDummyDriver);
            _acoustics.Initialize(_isDummyDriver);
            _director.Initialize(_root, _isDummyDriver);

            var sfxBus = GodotAudioDriverGuard.ResolveSafeBus("SFX");
            var ambBus = GodotAudioDriverGuard.ResolveSafeBus("Ambience");

            _enginePlayer = CreateDedicated3D("VehicleEngine3D", sfxBus, -14.0f, 6.5f, 68f);
            _weatherExteriorPlayer = CreateBedPlayer("WeatherExteriorStreetRain", ambBus, _weatherVolumeDb, _weatherPitch);
            _weatherInteriorRoofPlayer = CreateBedPlayer("WeatherInteriorRoofRain", ambBus, SilentBedDb, 0.88f);
            _hordeSwellPlayer = CreateBedPlayer("ZombieHordeSwellBed", ambBus, SilentBedDb, 1.0f);

            if (!_isDummyDriver && _weatherExteriorLoop != null)
            {
                _weatherExteriorPlayer.Stream = _weatherExteriorLoop;
                _weatherExteriorPlayer.Play();
            }
        }

        private bool _hardMuted;

        public void StopAllGameplayAudio()
        {
            _hardMuted = true;
            StopAndRelease2D(_weatherExteriorPlayer);
            StopAndRelease2D(_weatherInteriorRoofPlayer);
            StopAndRelease2D(_hordeSwellPlayer);
            StopAndRelease3D(_enginePlayer);
            _engineActive = false;
            _director.StopAllGameplayAudio();
        }

        public void ResumeGameplayAudio()
        {
            _hardMuted = false;
            _director.ResumeGameplayAudio();
        }

        public void Shutdown()
        {
            _voicePool.Shutdown();
            _acoustics.Shutdown();
            _director.Shutdown();
            StopAndRelease2D(_weatherExteriorPlayer);
            StopAndRelease2D(_weatherInteriorRoofPlayer);
            StopAndRelease2D(_hordeSwellPlayer);
            StopAndRelease3D(_enginePlayer);
            _cues.Clear();
            _weatherExteriorLoop = null;
            _weatherInteriorRoofLoop = null;
            _hordeSwellLoop = null;
            _engineLoop = null;
            _engineActive = false;
            _enginePitchScale = MinEnginePitch;
            _isIndoors = false;
            _indoorMuffleDb = 0f;
            _interiorRoofRainDb = SilentBedDb;
            _hordeSwellDb = SilentBedDb;
            _nearbyZombieCount = 0;
            _root = null;
        }

        public void SetIndoorState(bool isIndoors) => _isIndoors = isIndoors;
        public void SetListenerPosition(Vector3 pos) => _listenerPos = pos;

        public bool PlaySpatialCue(string cueName, Vector3 worldPos, float pitchScale = 1.0f) =>
            PlaySpatialCueInternal(cueName, worldPos, pitchScale, 0f, 0, null);

        public bool PlaySurfaceFootstep(FootstepSurface surface, FootstepGait gait, Vector3 worldPos)
        {
            if (_root == null) return false;
            var sample = GodotFootstepAcoustics.BuildSample(surface, gait, ref _rngState);
            _lastFootstepSurface = surface;
            _lastFootstepGait = gait;

            AudioStream stream = null;
            if (!_isDummyDriver && _library != null)
                _library.TryPickOneShotStream(sample.BankKey, out stream);
            if (stream == null && _cues.TryGetValue(sample.FallbackCueKey, out var fallback))
                stream = fallback;

            var prof = GodotAudioSemanticCatalog.GetSpatialProfile(sample.FallbackCueKey);
            var cutoff = _isIndoors ? MathF.Min(prof.CutoffHz, 3400f) : prof.CutoffHz;
            var req = new SpatialVoiceRequest(
                stream, worldPos, _listenerPos, sample.MaxDistanceM, prof.UnitSizeM,
                prof.AttenuationModel, sample.EffectiveVolumeDb, sample.EffectivePitch,
                cutoff, 0.22f, 60, SpatialVoiceCategory.Footstep);
            return _voicePool.TryPlay(req);
        }

        public bool PlayZombieGroan3D(int zombieId, Vector3 worldPos, float pitchScale = 1.0f, float cooldownSec = 7.5f)
        {
            if (_root == null) return false;
            if (!_voicePool.TryConsumeEntityCooldown(zombieId, cooldownSec)) return false;
            return PlaySpatialCueInternal("zombie_groan", worldPos, pitchScale, 0f, zombieId, null);
        }

        public void UpdateWeather(WeatherPreset weather, float dt)
        {
            if (_hardMuted) return;
            _currentWeather = weather;
            var (label, targetExtDb, targetPitch, targetRoofDb) = weather switch
            {
                WeatherPreset.Storm => ("storm_downpour", -11.0f, 1.20f, -16.5f),
                WeatherPreset.Overcast => ("overcast_drizzle", -18.5f, 1.00f, -23.5f),
                _ => ("clear_breeze", -26.0f, 0.85f, SilentBedDb)
            };

            _activeWeatherAmbience = label;
            var isRain = weather == WeatherPreset.Storm || weather == WeatherPreset.Overcast;
            _weatherAcousticMode = isRain
                ? (_isIndoors ? "interior_rain_on_roof" : "exterior_street_rain")
                : (_isIndoors ? "sheltered_calm" : "open_air_calm");

            var blend = dt > 0f ? 1f - MathF.Exp(-2.5f * Math.Clamp(dt, 0.001f, 0.5f)) : 1f;
            var muffleBlend = dt > 0f ? 1f - MathF.Exp(-5.5f * Math.Clamp(dt, 0.001f, 0.5f)) : 1f;
            var targetMuffle = _isIndoors ? IndoorWeatherMuffleDb : 0f;
            var goalRoofDb = (_isIndoors && isRain) ? targetRoofDb : SilentBedDb;
            var shelteredPitch = _isIndoors ? targetPitch * 0.92f : targetPitch;

            _weatherVolumeDb += (targetExtDb - _weatherVolumeDb) * blend;
            _indoorMuffleDb += (targetMuffle - _indoorMuffleDb) * muffleBlend;
            _interiorRoofRainDb += (goalRoofDb - _interiorRoofRainDb) * muffleBlend;
            _weatherPitch += (shelteredPitch - _weatherPitch) * blend;

            if (weather != _lastNotifiedWeather || _isIndoors != _lastNotifiedIndoors)
            {
                _lastNotifiedWeather = weather;
                _lastNotifiedIndoors = _isIndoors;
                OnWeatherOrIndoorChanged?.Invoke(weather, _isIndoors);
            }

            SyncWeatherPlayers();
        }

        public void UpdateEngine(bool vehicleActive, bool isHorse, Vector3 worldPos, float speedKmh, float dt)
        {
            if (_hardMuted) return;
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

            _enginePitchScale = _engineActive ? _enginePitchScale + (targetPitch - _enginePitchScale) * blend : targetPitch;
            _engineVolumeDb += (targetDb - _engineVolumeDb) * blend;
            _engineActive = true;

            var engPos = worldPos + new Vector3(0f, 0.9f, 0f);
            if (_enginePlayer.IsInsideTree()) _enginePlayer.GlobalPosition = engPos;
            else _enginePlayer.Position = engPos;
            _enginePlayer.PitchScale = _enginePitchScale;
            _enginePlayer.VolumeDb = _engineVolumeDb;
            if (!_isDummyDriver && !_enginePlayer.Playing && _engineLoop != null)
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
            if (_hardMuted) return;
            if (_root == null || dt <= 0f) return;
            _listenerPos = anchorPos;
            _voicePool.AdvanceClock(dt);

            var cutawayIdx = _mainHost?.Subsystems?.InteriorSystem?.ActiveCutawayBuildingIndex ?? -1;
            _isIndoors = cutawayIdx >= 0;
            UpdateWeather(weather, dt);
            _acoustics.Update(_isIndoors, dt, _onTailReady);

            var driving = drive != null && drive.IsActive;
            UpdateEngine(driving, drive != null && drive.IsHorse, driving ? drive.Position : anchorPos, driving ? drive.SpeedKmh : 0f, dt);

            if (!driving) TickFootsteps(frame?.Player, anchorPos, weather, dt);
            TickZombieGroansAndHorde(frame?.Zombies, anchorPos, dt, out var closeThreats);

            var simHours = frame?.SimHours ?? 10.5f;
            var outbreak01 = frame?.Outbreak ?? 0f;
            _director.Update(simHours, outbreak01, frame?.OutbreakPhase, _nearbyZombieCount, closeThreats, dt, _isIndoors);
        }

        private bool PlaySpatialCueInternal(
            string cueName, Vector3 worldPos, float pitchScale, float extraVolumeDb,
            int sourceEntityId, AudioStream overrideStream)
        {
            if (_root == null || string.IsNullOrWhiteSpace(cueName)) return false;
            var key = cueName.Trim().ToLowerInvariant();
            var isWeapon = GodotIndoorAcousticsController.IsWeaponFireCue(key);
            var stream = overrideStream ?? ResolveStreamForCue(key);
            if (stream == null && !_cues.ContainsKey(key) && !isWeapon) return false;

            var prof = GodotAudioSemanticCatalog.GetSpatialProfile(key);
            var (priority, category, durSec) = GodotAudioSemanticCatalog.GetVoiceMeta(key);
            var maxDist = prof.MaxDistanceM;
            var volDb = prof.BaseVolumeDb + extraVolumeDb + (_isIndoors ? -1.5f : 0f);
            var cutoff = _isIndoors ? MathF.Min(prof.CutoffHz, 2800f) : prof.CutoffHz;

            if (isWeapon)
            {
                var wSpec = _acoustics.ResolveWeaponSpec(key, _isIndoors);
                maxDist = wSpec.PrimaryMaxDistanceM;
                volDb = prof.BaseVolumeDb + wSpec.PrimaryVolumeOffsetDb + extraVolumeDb;
                cutoff = wSpec.PrimaryCutoffHz;
                _acoustics.QueueWeaponTail(wSpec, worldPos);
                _director.NotifyCombatActivity(5.5f);
            }
            else if (category == SpatialVoiceCategory.Melee || category == SpatialVoiceCategory.ZombieAttack)
            {
                _director.NotifyCombatActivity(4.0f);
            }

            var req = new SpatialVoiceRequest(
                stream, worldPos, _listenerPos, maxDist, prof.UnitSizeM, prof.AttenuationModel,
                volDb, pitchScale, cutoff, durSec, priority, category, sourceEntityId);
            return _voicePool.TryPlay(req);
        }

        private AudioStream ResolveStreamForCue(string key)
        {
            if (!_isDummyDriver && _library != null &&
                GodotAudioSemanticCatalog.TryResolveRealBank(key, _library.Catalog, out var bank) &&
                _library.TryPickOneShotStream(bank, out var realClip))
                return realClip;
            return _cues.TryGetValue(key, out var proc) ? proc : null;
        }

        private void DispatchPendingAcousticTail(PendingAcousticTail tail)
        {
            if (_root == null) return;
            var stream = _cues.TryGetValue(tail.CueKey, out var proc) ? proc : null;
            var prof = GodotAudioSemanticCatalog.GetSpatialProfile(tail.CueKey);
            var req = new SpatialVoiceRequest(
                stream, tail.WorldPos, _listenerPos, tail.MaxDistanceM, prof.UnitSizeM,
                prof.AttenuationModel, tail.VolumeDb, tail.PitchScale, tail.CutoffHz,
                0.55f, 75, SpatialVoiceCategory.Weapon);
            _voicePool.TryPlay(req);
        }

        private void TickFootsteps(GameSimPlayerDto player, Vector3 anchorPos, WeatherPreset weather, float dt)
        {
            if (player == null || !player.Moving || player.Speed < 0.35f)
            {
                _footstepAccum = 0f;
                return;
            }
            var gait = GodotFootstepAcoustics.ClassifyGait(_mainHost?.StealthAudio?.CurrentStance, player.Speed);
            var cadence = gait switch
            {
                FootstepGait.Crouch => 0.56f,
                FootstepGait.Sprint => 0.25f,
                _ => Math.Clamp(0.52f - player.Speed * 0.045f, 0.28f, 0.50f)
            };
            _footstepAccum += dt;
            if (_footstepAccum < cadence) return;
            _footstepAccum = 0f;

            var surface = GodotFootstepAcoustics.ClassifySurface(_mainHost?.WorldScene, anchorPos, _isIndoors, weather);
            PlaySurfaceFootstep(surface, gait, anchorPos);
        }

        private void TickZombieGroansAndHorde(
            List<GameSimZombieDto> zombies, Vector3 anchorPos, float dt, out int closeThreatCount)
        {
            closeThreatCount = 0;
            if (zombies == null || zombies.Count == 0)
            {
                _nearbyZombieCount = 0;
                UpdateHordeSwell(0, dt);
                return;
            }

            var nearby = 0;
            var bestDistSq = 40f * 40f;
            GameSimZombieDto groanCandidate = null;

            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                var dx = z.X - anchorPos.X;
                var dz = z.Z - anchorPos.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq > 38f * 38f) continue;
                nearby++;
                if (dSq <= 14f * 14f || IsZombieAggressive(z.State)) closeThreatCount++;
                if (dSq < bestDistSq) { bestDistSq = dSq; groanCandidate = z; }
            }

            _nearbyZombieCount = nearby;
            UpdateHordeSwell(nearby, dt);

            _groanAccum -= dt;
            if (_groanAccum > 0f || groanCandidate == null) return;
            _groanAccum = nearby >= 12 ? 0.85f : nearby >= 4 ? 1.45f : 2.8f;

            var pitch = 0.88f + (Math.Abs(groanCandidate.Id) % 7) * 0.035f;
            var pos = new Vector3(groanCandidate.X, anchorPos.Y + 1.4f, groanCandidate.Z);
            PlayZombieGroan3D(groanCandidate.Id, pos, pitch, cooldownSec: 7.5f);
        }

        private void UpdateHordeSwell(int nearbyZombies, float dt)
        {
            var t = Math.Clamp((nearbyZombies - 5f) / 19f, 0f, 1f);
            var targetDb = t > 0.01f ? -36f + t * 21f + (_isIndoors ? -5f : 0f) : SilentBedDb;
            var blend = dt > 0f ? 1f - MathF.Exp(-2.2f * Math.Clamp(dt, 0.001f, 0.5f)) : 1f;
            _hordeSwellDb += (targetDb - _hordeSwellDb) * blend;
            SyncBedPlayer(_hordeSwellPlayer, _hordeSwellLoop, _hordeSwellDb, 0.94f + t * 0.12f);
        }

        private void SyncWeatherPlayers()
        {
            var extDb = _weatherVolumeDb + (_isIndoors ? -11.0f : 0f);
            SyncBedPlayer(_weatherExteriorPlayer, _weatherExteriorLoop, extDb, _weatherPitch);
            SyncBedPlayer(_weatherInteriorRoofPlayer, _weatherInteriorRoofLoop, _interiorRoofRainDb, 0.88f);
        }

        private void SyncBedPlayer(AudioStreamPlayer player, AudioStream stream, float volumeDb, float pitch)
        {
            if (player == null || !GodotObject.IsInstanceValid(player) || _isDummyDriver) return;
            var active = volumeDb > SilentBedDb + 2.0f && stream != null;
            if (!active)
            {
                player.VolumeDb = SilentBedDb;
                if (player.Playing) player.Stop();
                return;
            }
            if (!player.Playing)
            {
                player.VolumeDb = SilentBedDb;
                player.Stream = stream;
                player.Play();
            }
            player.VolumeDb = volumeDb;
            player.PitchScale = pitch;
        }

        private static bool IsZombieAggressive(string state) =>
            !string.IsNullOrEmpty(state) &&
            (string.Equals(state, "chase", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(state, "attack", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(state, "alert", StringComparison.OrdinalIgnoreCase));

        private AudioStreamPlayer3D CreateDedicated3D(string name, string bus, float volumeDb, float unitSize, float maxDist)
        {
            var p = new AudioStreamPlayer3D
            {
                Name = name, Bus = bus, VolumeDb = volumeDb, UnitSize = unitSize, MaxDistance = maxDist,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance
            };
            _root.AddChild(p);
            return p;
        }

        private AudioStreamPlayer CreateBedPlayer(string name, string bus, float volumeDb, float pitch)
        {
            var p = new AudioStreamPlayer { Name = name, Bus = bus, VolumeDb = volumeDb, PitchScale = pitch };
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
    }
}
