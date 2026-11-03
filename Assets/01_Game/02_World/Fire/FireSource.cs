// Scope: F1a world fire - one MonoBehaviour owner for one fire's state, tuning and port handles.
using System;
using System.Globalization;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     The gameplay fire placed on a campfire root, a projectile impact anchor or a world-dressing
    ///     prop. It owns a <see cref="FireState" />, registers with the <see cref="FireDirector" /> while
    ///     enabled, and pushes its logical state to the visual, audio and structure-lit ports. Nothing
    ///     here depends on a visual being granted: the rules keep running if the port returns 0.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FireSource : MonoBehaviour, IStructureLitSource
    {
        private const float ReleaseFadeSeconds = 0.5f;

        [SerializeField] private string _presetKey = FireTuningCatalog.CampfireKey;
        [SerializeField] private FireDef _def;
        [SerializeField] private bool _isStructure;
        [SerializeField] private bool _startLit;
        [SerializeField] private FireVisualPriority _visualPriority = FireVisualPriority.PlayerBase;

        private FireState _state;
        private FireTuning _tuning;
        private FireDirector _director;
        private int _visualHandle;
        private int _audioHandle;
        private float _lastPushedLitIntensity;

        /// <summary>Persistent identity for a structure fire; null for a free-standing fire.</summary>
        public string PersistKey { get; set; }

        /// <summary>True while the fire is igniting or burning (Dying is already unlit).</summary>
        public bool IsLit => _state.Phase == FirePhase.Igniting || _state.Phase == FirePhase.Burning;

        public float Intensity01 => _state.Intensity01;

        public FirePhase Phase => _state.Phase;

        public FireTier Tier => _tuning != null ? _tuning.Tier : FireTier.Small;

        public string PresetKey => _presetKey;

        /// <summary>Raised on every lit-state edge: true on Igniting/Burning, false on Dying or Out.</summary>
        public event Action<FireSource, bool> LitChanged;

        internal ref FireState State => ref _state;

        internal FireTuning Tuning => _tuning;

        internal bool IsStructure => _isStructure;

        /// <summary>Seconds until the director may tick this source again (cadence LOD).</summary>
        internal float CadenceCountdown { get; set; }

        /// <summary>Director clock stamp for the next Big-fire noise republish; 0 means "not scheduled".</summary>
        internal float NextNoiseAt { get; set; }

        private void OnEnable()
        {
            _tuning = ResolveTuning();
            if (_isStructure) ResolveStructureIdentity();

            var director = FireDirector.EnsureInstance();
            _director = director;
            if (director != null) director.Register(this);

            if (_isStructure)
            {
                if (director != null) RestoreStructureRecord();
                PushStructureLit(IsLit, Intensity01);
                return;
            }

            if (director != null && _startLit) Ignite(1f);
        }

        private void OnDisable()
        {
            StashStructureRecord();

            var director = _director != null ? _director : FireDirector.Instance;
            if (director != null) director.Unregister(this);

            _director = null;
            ReleaseVisual(0f);
            StopAudioLoop();
        }

        private void StashStructureRecord()
        {
            if (!_isStructure) return;
            if (_state.Phase == FirePhase.Out) return;
            if (string.IsNullOrEmpty(PersistKey)) return;
            if (FireDirector.IsShuttingDown) return;

            var record = BuildSaveRecord();
            FireSaveCache.Put(in record);
        }

        /// <summary>Starts or re-fires this source. Fuel is ignored by timed and permanent presets.</summary>
        public void Ignite(float fuelUnits)
        {
            if (_tuning == null) _tuning = ResolveTuning();

            var wasLit = IsLit;
            FireRules.Ignite(ref _state, _tuning, FireDirector.NowGameHour(), fuelUnits);
            ApplyLitEdge(wasLit, true);
            PushVisual();
        }

        public void AddFuel(float fuelUnits)
        {
            if (_tuning == null) return;

            var wasLit = IsLit;
            FireRules.AddFuel(ref _state, _tuning, FireDirector.NowGameHour(), fuelUnits);
            ApplyLitEdge(wasLit, true);
            PushStructureLitIfChanged();
        }

        public void Extinguish(FireOutReason reason)
        {
            if (_tuning == null) _tuning = ResolveTuning();

            var wasLit = IsLit;
            FireRules.Extinguish(ref _state, reason);
            ApplyLitEdge(wasLit, false);
            PushVisual();
        }

        // ---------------------------------------------------------------- director tick

        internal void ApplyTick(float realDeltaSeconds, double nowGameHour, double gameHoursDelta, float rain01)
        {
            var wasLit = IsLit;
            var input = new FireTickInput(nowGameHour, realDeltaSeconds, gameHoursDelta, rain01);
            FireRules.Tick(ref _state, _tuning, in input);
            ApplyLitEdge(wasLit, false);
            if (_state.Phase != FirePhase.Out) PushVisual();
            PushStructureLitIfChanged();
        }

        // ---------------------------------------------------------------- save and restore

        internal FireSaveRecord BuildSaveRecord()
        {
            var position = transform.position;
            return new FireSaveRecord
            {
                Kind = _isStructure ? FireSaveKind.Structure : FireSaveKind.FreeStanding,
                StructureId = _isStructure ? PersistKey : null,
                DefKey = _presetKey,
                X = position.x,
                Y = position.y,
                Z = position.z,
                BurnEndGameHour = _state.BurnEndGameHour,
                RemainingSeconds = _state.RemainingSeconds,
                Phase = _state.Phase,
            };
        }

        /// <summary>Installs a persisted record and catches the clock up. False when it is already spent.</summary>
        internal bool RestoreFromRecord(in FireSaveRecord record, double nowGameHour)
        {
            _state = default;
            _state.Phase = record.Phase;
            _state.BurnEndGameHour = record.BurnEndGameHour;
            _state.RemainingSeconds = record.RemainingSeconds;
            _state.Intensity01 = record.Phase == FirePhase.Out ? 0f : 1f;
            if (_state.Phase == FirePhase.Out) return false;

            var alive = FireRules.CatchUp(ref _state, _tuning, nowGameHour);
            ApplyLitEdge(false, false);
            PushVisual();
            return alive && _state.Phase != FirePhase.Out;
        }

        private void RestoreStructureRecord()
        {
            if (string.IsNullOrEmpty(PersistKey)) return;
            if (!FireSaveCache.TryTake(PersistKey, out var record)) return;

            RestoreFromRecord(record, FireDirector.NowGameHour());
        }

        // ---------------------------------------------------------------- test and spawn helpers

        /// <summary>Sets the preset on an inactive spawn before OnEnable runs.</summary>
        internal void ConfigureForSpawn(string presetKey)
        {
            _presetKey = string.IsNullOrEmpty(presetKey) ? FireTuningCatalog.CampfireKey : presetKey;
            _def = null;
            _isStructure = false;
            _startLit = false;
            _tuning = ResolveTuning();
        }

        /// <summary>Sets serialized state on an inactive object; the EditMode tests add the component that way.</summary>
        internal void ConfigureForTests(string presetKey, bool isStructure, bool startLit)
        {
            _presetKey = string.IsNullOrEmpty(presetKey) ? FireTuningCatalog.CampfireKey : presetKey;
            _def = null;
            _isStructure = isStructure;
            _startLit = startLit;
            _tuning = ResolveTuning();
        }

        // ---------------------------------------------------------------- audio handle (director-owned)

        internal bool HasAudioLoop => _audioHandle != 0;

        internal void StartAudioLoop()
        {
            if (_audioHandle != 0) return;

            _audioHandle = FirePorts.Audio.StartLoop(Tier, transform);
        }

        internal void SetAudioVolume(float volume01)
        {
            if (_audioHandle == 0) return;

            FirePorts.Audio.SetLoop(_audioHandle, volume01);
        }

        internal void StopAudioLoop()
        {
            if (_audioHandle == 0) return;

            FirePorts.Audio.StopLoop(_audioHandle);
            _audioHandle = 0;
        }

        // ---------------------------------------------------------------- edges and ports

        private void ApplyLitEdge(bool wasLit, bool publishIgnitionNoise)
        {
            var lit = IsLit;
            if (lit) AcquireVisualIfNeeded();

            if (lit != wasLit)
            {
                if (lit && publishIgnitionNoise) FireDirector.PublishFireNoise(this);
                LitChanged?.Invoke(this, lit);
                if (_isStructure) PushStructureLit(lit, lit ? _state.Intensity01 : 0f);
            }

            if (_state.Phase != FirePhase.Out) return;

            ReleaseVisual(ReleaseFadeSeconds);
            StopAudioLoop();
        }

        /// <summary>
        ///     Pushes the burn strength between lit edges using the shared core policy. StructurePointLight
        ///     only registers while the source reports a positive intensity, so the ignition edge (which
        ///     always starts at 0) is not enough: the light would never register and would never fade with
        ///     the fire.
        /// </summary>
        private void PushStructureLitIfChanged()
        {
            if (!_isStructure) return;
            if (!FireRules.ShouldPushStructureLit(IsLit, Intensity01, _lastPushedLitIntensity)) return;

            PushStructureLit(true, Intensity01);
        }

        private void PushStructureLit(bool lit, float intensity01)
        {
            FirePorts.StructureLit.SetLit(gameObject, lit, intensity01);
            _lastPushedLitIntensity = lit ? intensity01 : 0f;
        }

        private void AcquireVisualIfNeeded()
        {
            if (_visualHandle != 0) return;

            _visualHandle = FirePorts.Visual.Acquire(Tier, transform.position, transform.rotation, _visualPriority);
        }

        private void PushVisual()
        {
            if (_visualHandle == 0) return;

            FirePorts.Visual.Move(_visualHandle, transform.position, transform.rotation);
            FirePorts.Visual.SetIntensity(_visualHandle, _state.Intensity01);
        }

        private void ReleaseVisual(float fadeSeconds)
        {
            if (_visualHandle == 0) return;

            FirePorts.Visual.Release(_visualHandle, fadeSeconds);
            _visualHandle = 0;
        }

        // ---------------------------------------------------------------- resolution

        private FireTuning ResolveTuning()
        {
            if (_def != null) return _def.ToTuning();
            if (FireTuningCatalog.TryGet(_presetKey, out var tuning)) return tuning;

            return FireTuning.Campfire;
        }

        private void ResolveStructureIdentity()
        {
            var marker = GetComponentInParent<PlayerStructure>();
            if (marker == null) marker = GetComponentInChildren<PlayerStructure>(true);
            if (marker == null) return;
            if (marker.StructureId == 0L) return;

            PersistKey = marker.StructureId.ToString(CultureInfo.InvariantCulture);
        }
    }
}
