using System;
using System.Collections.Generic;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
using Zombera.Core.Environment;
#endif

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Pure ownership rule for duplicate directors, kept free of UnityEngine so the offline harness
    /// can link this file and exercise the same decision the Unity component makes.
    /// A configured director (profile + rng) beats an unconfigured one regardless of depth; among
    /// equals the shallower hierarchy wins. Releasing the current owner lets the next claim elect a
    /// remaining instance.
    /// </summary>
    public static class WeatherDirectorOwnership
    {
        public const int NoOwner = -1;

        /// <summary>Returns the winning instance id for an existing owner and a candidate.</summary>
        public static int Claim(
            int ownerId,
            bool ownerConfigured,
            int ownerDepth,
            int candidateId,
            bool candidateConfigured,
            int candidateDepth)
        {
            if (ownerId == NoOwner || ownerId == candidateId)
                return candidateId;

            return ShouldTakeOwnership(
                candidateConfigured, candidateDepth, ownerConfigured, ownerDepth)
                ? candidateId
                : ownerId;
        }

        /// <summary>Clears the owner id only when the releasing instance is the current owner.</summary>
        public static int Release(int ownerId, int instanceId) =>
            ownerId == instanceId ? NoOwner : ownerId;

        public static bool ShouldTakeOwnership(
            bool candidateConfigured,
            int candidateDepth,
            bool ownerConfigured,
            int ownerDepth)
        {
            if (candidateConfigured != ownerConfigured)
                return candidateConfigured;

            return candidateDepth < ownerDepth;
        }
    }

#if UNITY_5_3_OR_NEWER
    /// <summary>Deterministic weather selection using a dedicated RNG stream.</summary>
    [AddComponentMenu("Zombera/World/World Weather Director")]
    [DisallowMultipleComponent]
    public sealed class WorldWeatherDirector : MonoBehaviour, IWorldWeatherSource
    {
        [SerializeField] private WorldEnvironmentProfile _profile;

        private static WorldWeatherDirector _owner;

        private readonly Dictionary<IWorldWeatherConsumer, Action<WorldWeatherSnapshot>> _consumerHandlers = new();
        private WeatherSchedule _schedule;
        private WorldEnvironmentState _state = new();
        private WorldWeatherSnapshot _current = new("Clear", 0f, 0f, 0f, 18f);
        private bool _subscribedToClock;
        private bool _loggedPassiveDuplicate;
        private bool _loggedUnknownForceId;

        public event Action<WorldWeatherSnapshot> WeatherChanged;

        public WorldWeatherSnapshot Current
        {
            get
            {
                var owner = ResolveOwner();
                return owner != null ? owner.Current : _current;
            }
        }

        /// <summary>Incremented by <see cref="RestoreFromSave"/> so Enviro can apply the load instantly.</summary>
        public static int RestoreRevision { get; private set; }

        private bool IsConfigured => _profile != null && _schedule != null;

        private int OwnershipDepth => GetHierarchyDepth(transform);

        private void OnEnable()
        {
            TryClaimOwnership();
            if (_subscribedToClock) return;
            GameEnvironment.GameHoursAdvanced += OnGameHoursAdvanced;
            _subscribedToClock = true;
        }

        private void OnDisable()
        {
            if (_subscribedToClock)
            {
                GameEnvironment.GameHoursAdvanced -= OnGameHoursAdvanced;
                _subscribedToClock = false;
            }

            ReleaseOwnership();
        }

        private void OnDestroy()
        {
            ReleaseOwnership();
            WeatherChanged = null;
            _consumerHandlers.Clear();
        }

        private void OnGameHoursAdvanced(float deltaGameHours) => TickGameHours(deltaGameHours);

        /// <summary>
        /// Claims the single runtime slot. The duplicate on WorldBuilderStack stays passive and logs
        /// once; it re-checks on each clock tick so it can take over after the owner releases.
        /// </summary>
        private bool TryClaimOwnership()
        {
            var owner = _owner;
            if (owner == null)
            {
                _owner = this;
                return true;
            }

            var instanceId = GetInstanceID();
            var elected = WeatherDirectorOwnership.Claim(
                owner.GetInstanceID(),
                owner.IsConfigured,
                owner.OwnershipDepth,
                instanceId,
                IsConfigured,
                OwnershipDepth);

            if (elected == instanceId)
            {
                _owner = this;
                return true;
            }

            LogPassiveDuplicateOnce(owner);
            return false;
        }

        private void ReleaseOwnership()
        {
            var owner = _owner;
            if (owner == null) return;
            if (WeatherDirectorOwnership.Release(owner.GetInstanceID(), GetInstanceID()) ==
                WeatherDirectorOwnership.NoOwner)
                _owner = null;
        }

        private WorldWeatherDirector ResolveOwner()
        {
            var owner = _owner;
            return owner != null && !ReferenceEquals(owner, this) ? owner : null;
        }

        private void LogPassiveDuplicateOnce(WorldWeatherDirector owner)
        {
            if (_loggedPassiveDuplicate) return;
            _loggedPassiveDuplicate = true;
            Debug.Log(
                $"[WorldWeatherDirector] passive duplicate on {GetHierarchyPath(transform)}; " +
                $"owner is {GetHierarchyPath(owner.transform)}",
                this);
        }

        private static int GetHierarchyDepth(Transform start)
        {
            var depth = 0;
            for (var current = start; current != null; current = current.parent)
                depth++;
            return depth;
        }

        private static string GetHierarchyPath(Transform start)
        {
            var path = start.name;
            for (var current = start.parent; current != null; current = current.parent)
                path = current.name + "/" + path;
            return path;
        }

        public void Configure(WorldEnvironmentContext context)
        {
            if (context?.Profile != null)
                _profile = context.Profile;

            var rng = context?.Rng?.CreateStream(0x57454154) ??
                      new DeterministicRng(context?.Session.Seed ?? 1);

            _schedule = CreateSchedule(rng);
            var startId = _profile != null ? _profile.StartingWeatherId : "Clear";
            _schedule.Seed(startId);

            _state.ActiveWeatherId = _schedule.ActiveWeatherId;
            _state.HoursUntilNextChange = _schedule.HoursUntilNextChange;
            _state.Transition01 = 0f;

            // Configure promotes this instance over an unconfigured owner; a passive duplicate keeps
            // its schedule so it is usable if ownership is released later, but must not publish.
            if (!TryClaimOwnership()) return;
            Publish();
        }

        public void TickGameHours(float deltaGameHours)
        {
            if (!TryClaimOwnership()) return;
            if (_schedule == null || deltaGameHours <= 0f) return;
            if (!_schedule.Advance(deltaGameHours)) return;

            _state.ActiveWeatherId = _schedule.ActiveWeatherId;
            _state.HoursUntilNextChange = _schedule.HoursUntilNextChange;
            _state.Transition01 = 0f;
            Publish();
        }

        /// <summary>
        /// Subscribes a consumer once. The director owns the adapter delegate, so a repeated build
        /// stage cannot double-apply weather. A passive director forwards to the publisher so the
        /// consumer sees the same event stream as <see cref="Current"/>.
        /// </summary>
        public bool BindWeatherConsumer(IWorldWeatherConsumer consumer)
        {
            var owner = ResolveOwner();
            return owner != null
                ? owner.BindWeatherConsumer(consumer)
                : BindWeatherConsumerLocal(consumer);
        }

        private bool BindWeatherConsumerLocal(IWorldWeatherConsumer consumer)
        {
            if (consumer == null) return false;
            if (consumer is UnityEngine.Object unityConsumer && unityConsumer == null) return false;
            PruneDestroyedConsumers();
            if (_consumerHandlers.ContainsKey(consumer)) return false;

            Action<WorldWeatherSnapshot> handler = snapshot =>
            {
                if (consumer is UnityEngine.Object unityObject && unityObject == null) return;
                consumer.ApplyWeather(snapshot);
            };
            _consumerHandlers.Add(consumer, handler);
            WeatherChanged += handler;
            return true;
        }

        private void PruneDestroyedConsumers()
        {
            List<IWorldWeatherConsumer> stale = null;
            foreach (var pair in _consumerHandlers)
            {
                if (pair.Key is UnityEngine.Object unityObject && unityObject == null)
                    (stale ??= new List<IWorldWeatherConsumer>()).Add(pair.Key);
            }

            if (stale == null) return;
            for (var i = 0; i < stale.Count; i++)
            {
                WeatherChanged -= _consumerHandlers[stale[i]];
                _consumerHandlers.Remove(stale[i]);
            }
        }

        private WeatherSchedule CreateSchedule(DeterministicRng rng)
        {
            if (_profile == null)
                return new WeatherSchedule(null, null, 5f, 5f, rng);

            var entries = _profile.WeatherWeights;
            var count = entries?.Length ?? 0;
            var weatherIds = new string[count];
            var weights = new float[count];

            for (var i = 0; i < count; i++)
            {
                var entry = entries[i];
                weatherIds[i] = entry != null && !string.IsNullOrEmpty(entry.WeatherId)
                    ? entry.WeatherId
                    : "Clear";
                weights[i] = entry != null ? entry.Weight : 0f;
            }

            return new WeatherSchedule(
                weatherIds,
                weights,
                _profile.ChangeIntervalMinHours,
                _profile.ChangeIntervalMaxHours,
                rng);
        }

        private void Publish()
        {
            if (!ReferenceEquals(_owner, this)) return;

            var tuning = _profile != null ? _profile.GetWeatherTuning(_state.ActiveWeatherId) : null;
            var rain = tuning != null ? Mathf.Clamp01(tuning.Rain01) : 0f;
            var lightDim = tuning != null ? Mathf.Clamp01(tuning.LightDim01) : 0f;
            _state.Precipitation01 = rain;

            _current = new WorldWeatherSnapshot(
                _state.ActiveWeatherId,
                _state.Transition01,
                _state.WindStrength01,
                rain,
                _state.TemperatureCelsius);

            GameEnvironment.PublishWeather(_state.ActiveWeatherId, rain, lightDim);
            WeatherChanged?.Invoke(_current);
        }

        public WorldWeatherSaveSnapshot CaptureSnapshot()
        {
            var owner = ResolveOwner();
            return owner != null ? owner.CaptureSnapshot() : CaptureLocalSnapshot();
        }

        private WorldWeatherSaveSnapshot CaptureLocalSnapshot()
        {
            return new WorldWeatherSaveSnapshot(
                _current.WeatherId,
                _state.Transition01,
                _schedule != null ? _schedule.Rng.State : 0UL,
                _schedule != null ? _schedule.Rng.Stream : 0UL,
                _schedule != null ? _schedule.CaptureHoursRemaining() : _state.HoursUntilNextChange,
                _profile != null ? 1 : 1);
        }

        public void RestoreFromSave(Zombera.Core.EnvironmentSaveData data)
        {
            if (data == null) return;

            if (!TryClaimOwnership())
            {
                var owner = ResolveOwner();
                if (owner != null)
                    owner.RestoreFromSave(data);
                return;
            }

            RestoreLocal(data);
        }

        private void RestoreLocal(Zombera.Core.EnvironmentSaveData data)
        {
            _schedule ??= CreateSchedule(new DeterministicRng(1));
            if (data.weatherRngState != 0 || data.weatherRngStream != 0)
                _schedule.RestoreRng(data.weatherRngState, data.weatherRngStream);

            _schedule.Restore(data.weatherId, data.hoursUntilNextChange);
            _state.ActiveWeatherId = _schedule.ActiveWeatherId;
            _state.Transition01 = data.transitionProgress;
            _state.HoursUntilNextChange = _schedule.HoursUntilNextChange;

            RestoreRevision++;
            Publish();
        }

        /// <summary>
        /// Debug/test hook: makes a known weather id active for a hold window without touching the
        /// RNG. <paramref name="instant"/> reuses the save-restore path (incrementing
        /// <see cref="RestoreRevision"/> so Enviro applies it instantly); false blends like a normal
        /// schedule change. A passive duplicate forwards to the owner, matching
        /// <see cref="RestoreFromSave"/>.
        /// </summary>
        public void ForceWeather(string weatherId, bool instant, float holdGameHours) =>
            ForceWeatherInternal(weatherId, instant, holdGameHours);

        /// <summary>
        /// Static convenience for debug consoles/tests. The elected owner is cached; only an unknown
        /// owner falls back to a single scene lookup.
        /// </summary>
        public static bool TryForceWeather(string weatherId, bool instant, float holdGameHours)
        {
            var owner = _owner;
            if (owner == null)
                owner = FindFirstObjectByType<WorldWeatherDirector>();
            if (owner == null) return false;

            return owner.ForceWeatherInternal(weatherId, instant, holdGameHours);
        }

        private bool ForceWeatherInternal(string weatherId, bool instant, float holdGameHours)
        {
            if (!TryClaimOwnership())
            {
                var owner = ResolveOwner();
                return owner != null &&
                       owner.ForceWeatherInternal(weatherId, instant, holdGameHours);
            }

            if (!TryResolveForceWeatherId(weatherId, out var canonical))
            {
                LogUnknownForceIdOnce(weatherId);
                return false;
            }

            _schedule ??= CreateSchedule(new DeterministicRng(1));
            if (!_schedule.Force(canonical, holdGameHours)) return false;

            _state.ActiveWeatherId = _schedule.ActiveWeatherId;
            _state.HoursUntilNextChange = _schedule.HoursUntilNextChange;
            _state.Transition01 = instant ? 1f : 0f;

            if (instant)
                RestoreRevision++;

            Publish();
            return true;
        }

        private bool TryResolveForceWeatherId(string weatherId, out string canonical)
        {
            canonical = null;
            if (string.IsNullOrEmpty(weatherId)) return false;

            var row = _profile != null ? _profile.GetWeatherTuning(weatherId) : null;
            if (row != null)
            {
                canonical = row.WeatherId;
                return true;
            }

            return WeatherForce.TryResolve(_schedule, weatherId, out canonical);
        }

        private void LogUnknownForceIdOnce(string weatherId)
        {
            if (_loggedUnknownForceId) return;
            _loggedUnknownForceId = true;
            Debug.LogWarning(
                $"[WorldWeatherDirector] ignoring unknown weather id '{weatherId}'",
                this);
        }
    }
#endif

    public readonly struct WorldWeatherSaveSnapshot
    {
        public WorldWeatherSaveSnapshot(
            string weatherId,
            float transitionProgress,
            ulong rngState,
            ulong rngStream,
            float hoursUntilNextChange,
            int profileVersion)
        {
            WeatherId = weatherId ?? "Clear";
            TransitionProgress = transitionProgress;
            RngState = rngState;
            RngStream = rngStream;
            HoursUntilNextChange = hoursUntilNextChange;
            ProfileVersion = profileVersion;
        }

        public string WeatherId { get; }
        public float TransitionProgress { get; }
        public ulong RngState { get; }
        public ulong RngStream { get; }
        public float HoursUntilNextChange { get; }
        public int ProfileVersion { get; }
    }
}
