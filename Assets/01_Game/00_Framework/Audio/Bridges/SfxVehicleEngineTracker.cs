using UnityEngine;
using Zombera.Core;
using Zombera.World.Traffic;

namespace Zombera.Audio
{
    /// <summary>
    ///     Engine loops for the nearest few bound traffic cars and bikes. Each poll picks the nearest
    ///     <see cref="_maxCars" /> non-bike cars and <see cref="_maxBikes" /> bikes inside the radius,
    ///     diffs those ids against a fixed loop table, starts/stops only what changed, and retunes every
    ///     live loop from the snapshot speed. Honks are event-driven, so no car state is polled for them.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Sfx Vehicle Engine Tracker")]
    public sealed partial class SfxVehicleEngineTracker : MonoBehaviour
    {
        private const int VehicleCapacity = 32;
        private const int LoopTableCapacity = 64;
        private const int CandidateCar = 0;
        private const int CandidateBike = 1;
        private const string TagEngine = "vehicle.engine";
        private const string TagHorn = "vehicle.horn";
        private const string TagCrash = "vehicle.crash";

        [SerializeField] [Min(1f)] private float _pollHz = 4f;
        [SerializeField] [Min(0f)] private float _radius = 70f;
        [SerializeField] [Min(0)] private int _maxCars = 4;
        [SerializeField] [Min(0)] private int _maxBikes = 2;
        [SerializeField] [Min(0.01f)] private float _idlePitch = 0.8f;
        [SerializeField] [Min(0.01f)] private float _topPitch = 1.4f;
        [SerializeField] [Min(0.1f)] private float _topSpeed = 14f;
        [SerializeField] [Range(0f, 1f)] private float _minVolume = 0.35f;
        [SerializeField] private SfxService _service;
        [SerializeField] private SfxCueLibrary _library;
        [SerializeField] private Transform _listener;

        private readonly SfxCandidate[] _carCandidates = new SfxCandidate[VehicleCapacity];
        private readonly SfxCandidate[] _bikeCandidates = new SfxCandidate[VehicleCapacity];
        private readonly TrafficCarSnapshot[] _carSnapshots = new TrafficCarSnapshot[VehicleCapacity];
        private readonly TrafficCarSnapshot[] _bikeSnapshots = new TrafficCarSnapshot[VehicleCapacity];
        private readonly int[] _carPicked = new int[VehicleCapacity];
        private readonly int[] _bikePicked = new int[VehicleCapacity];
        private readonly SfxCandidate[] _picked = new SfxCandidate[VehicleCapacity * 2];
        private readonly int[] _pickedIds = new int[VehicleCapacity * 2];
        private readonly int[] _startIds = new int[VehicleCapacity * 2];
        private readonly int[] _stopIds = new int[VehicleCapacity * 2];
        private readonly int[] _drainHandles = new int[LoopTableCapacity];
        private readonly SfxLoopTable _loops = new(LoopTableCapacity);
        private TrafficSystem _subscribed;
        private float _nextPollTime;
        private float _nextListenerResolveTime;
        private int _pickedCount;

        private void OnEnable()
        {
            SfxVehicleOneShots.HornRequested += OnVehicleHorn;
            SfxVehicleOneShots.CrashRequested += OnVehicleCrash;
        }

        private void OnDisable()
        {
            SfxVehicleOneShots.HornRequested -= OnVehicleHorn;
            SfxVehicleOneShots.CrashRequested -= OnVehicleCrash;
            StopAllLoops();
            Unsubscribe();
            _pickedCount = 0;
        }

        private void Update()
        {
            var traffic = TrafficSystem.Active;
            if (traffic != _subscribed)
            {
                Subscribe(traffic);
                StopAllLoops();
            }

            if (!GameplayActive() || (traffic == null && SfxEngineSources.Count == 0))
            {
                StopAllLoops();
                return;
            }

            var now = Time.time;
            if (now < _nextPollTime) return;
            _nextPollTime = now + 1f / Mathf.Max(1f, _pollHz);
            ResolveListener(now);
            Poll(traffic);
        }

        private void ResolveListener(float now)
        {
            if (_listener != null || now < _nextListenerResolveTime) return;
            _nextListenerResolveTime = now + 1f;
            var listener = FindFirstObjectByType<AudioListener>();
            if (listener != null) _listener = listener.transform;
        }

        private void Poll(TrafficSystem traffic)
        {
            var listenerPosition = _listener != null ? _listener.position : transform.position;
            var carCount = FillCars(traffic, listenerPosition);
            var bikeCount = FillBikes(traffic, listenerPosition);
            var sourceCount = FillSources();
            AppendSourceCandidates(_sourceSnapshot, sourceCount, listenerPosition, _radius * _radius,
                _carCandidates, carCount, _bikeCandidates, bikeCount, out carCount, out bikeCount);
            var maxCars = Mathf.Clamp(_maxCars, 0, _carPicked.Length);
            var maxBikes = Mathf.Clamp(_maxBikes, 0, _bikePicked.Length);
            var cars = SfxNearestSelector.Select(listenerPosition, _carCandidates, carCount, maxCars, _carPicked);
            var bikes = SfxNearestSelector.Select(listenerPosition, _bikeCandidates, bikeCount, maxBikes,
                _bikePicked);
            MergePicked(cars, bikes);

            _loops.BeginPoll();
            _loops.Diff(_pickedIds, _pickedCount, _startIds, out var startCount, _stopIds, out var stopCount);
            StopDropped(stopCount);
            StartNew(startCount);
            UpdateLiveParams();
        }

        private int FillCars(TrafficSystem traffic, Vector3 listenerPosition)
        {
            var count = 0;
            if (traffic == null) return 0;
            var radiusSqr = _radius * _radius;
            var total = traffic.ActiveCarCount;
            for (var i = 0; i < total && count < _carCandidates.Length; i++)
            {
                if (!traffic.TryGetActiveCar(i, out var car)) continue;
                if (car.IsBike || car.Transform == null) continue;
                var position = car.Transform.position;
                if ((position - listenerPosition).sqrMagnitude > radiusSqr) continue;
                _carSnapshots[count] = car;
                _carCandidates[count] = new SfxCandidate(car.Id, position, count, CandidateCar);
                count++;
            }

            return count;
        }

        private int FillBikes(TrafficSystem traffic, Vector3 listenerPosition)
        {
            var count = 0;
            if (traffic == null) return 0;
            var radiusSqr = _radius * _radius;
            var total = traffic.ActiveCarCount;
            for (var i = 0; i < total && count < _bikeCandidates.Length; i++)
            {
                if (!traffic.TryGetActiveCar(i, out var car)) continue;
                if (!car.IsBike || car.Transform == null) continue;
                var position = car.Transform.position;
                if ((position - listenerPosition).sqrMagnitude > radiusSqr) continue;
                _bikeSnapshots[count] = car;
                _bikeCandidates[count] = new SfxCandidate(car.Id, position, count, CandidateBike);
                count++;
            }

            return count;
        }

        private void MergePicked(int carCount, int bikeCount)
        {
            var total = 0;
            for (var i = 0; i < carCount && total < _picked.Length; i++)
                total = Append(_carCandidates[_carPicked[i]], total);
            for (var i = 0; i < bikeCount && total < _picked.Length; i++)
                total = Append(_bikeCandidates[_bikePicked[i]], total);
            _pickedCount = total;
        }

        private int Append(SfxCandidate candidate, int total)
        {
            _picked[total] = candidate;
            _pickedIds[total] = candidate.Id;
            return total + 1;
        }

        private void StopDropped(int stopCount)
        {
            var service = ResolveService();
            for (var i = 0; i < stopCount; i++)
            {
                var id = _stopIds[i];
                if (!_loops.TryGetHandle(id, out var handle)) continue;
                if (service != null) service.StopLoop(handle);
                _loops.Remove(id);
            }
        }

        private void StartNew(int startCount)
        {
            var service = ResolveService();
            for (var i = 0; i < startCount; i++)
            {
                if (!TryFindPicked(_startIds[i], out var candidate)) continue;
                if (service == null || _library == null) continue;
                var cue = _library.Get(CueKindFor(candidate));
                if (cue == null) continue;
                var follow = TransformFor(candidate);
                if (follow == null) continue;
                var handle = service.StartLoop(cue, follow, TagEngine);
                if (handle == 0) continue;
                _loops.Set(candidate.Id, handle);
                ApplyParams(service, handle, candidate);
            }
        }

        private void UpdateLiveParams()
        {
            var service = ResolveService();
            if (service == null) return;
            for (var i = 0; i < _pickedCount; i++)
            {
                if (!_loops.TryGetHandle(_picked[i].Id, out var handle)) continue;
                ApplyParams(service, handle, _picked[i]);
            }
        }

        private void ApplyParams(SfxService service, int handle, SfxCandidate candidate)
        {
            var speed = SpeedFor(candidate);
            var pitch = SfxEngineTuning.Pitch(speed, _topSpeed, _idlePitch, _topPitch);
            var volume = SfxEngineTuning.Volume(speed, _topSpeed, _minVolume);
            service.SetLoopParams(handle, volume, pitch);
        }

        private bool TryFindPicked(int id, out SfxCandidate candidate)
        {
            for (var i = 0; i < _pickedCount; i++)
            {
                if (_picked[i].Id != id) continue;
                candidate = _picked[i];
                return true;
            }

            candidate = default;
            return false;
        }

        private float SpeedFor(SfxCandidate candidate)
        {
            if (candidate.Kind == CandidateSourceKind)
            {
                var source = SourceFor(candidate);
                return source != null ? source.SpeedMetersPerSecond : 0f;
            }

            if (candidate.Payload < 0) return 0f;
            if (candidate.Kind == CandidateBike)
                return candidate.Payload < _bikeSnapshots.Length
                    ? _bikeSnapshots[candidate.Payload].SpeedMetersPerSecond
                    : 0f;
            return candidate.Payload < _carSnapshots.Length
                ? _carSnapshots[candidate.Payload].SpeedMetersPerSecond
                : 0f;
        }

        private Transform TransformFor(SfxCandidate candidate)
        {
            if (candidate.Kind == CandidateSourceKind)
            {
                var source = SourceFor(candidate);
                return source != null ? source.Transform : null;
            }

            if (candidate.Payload < 0) return null;
            if (candidate.Kind == CandidateBike)
                return candidate.Payload < _bikeSnapshots.Length
                    ? _bikeSnapshots[candidate.Payload].Transform
                    : null;
            return candidate.Payload < _carSnapshots.Length
                ? _carSnapshots[candidate.Payload].Transform
                : null;
        }

        private void StopAllLoops()
        {
            var count = _loops.Drain(_drainHandles);
            if (count == 0) return;
            var service = ResolveService();
            if (service == null) return;
            for (var i = 0; i < count; i++) service.StopLoop(_drainHandles[i]);
        }

        private SfxService ResolveService()
        {
            return _service != null ? _service : SfxService.Instance;
        }

        private void Subscribe(TrafficSystem traffic)
        {
            Unsubscribe();
            _subscribed = traffic;
            if (traffic != null) traffic.CarHonked += OnCarHonked;
        }

        private void Unsubscribe()
        {
            if (_subscribed != null) _subscribed.CarHonked -= OnCarHonked;
            _subscribed = null;
        }

        private void OnCarHonked(int carId, Vector3 position)
        {
            PlayHorn(position);
        }

        private void OnVehicleHorn(Vector3 position)
        {
            PlayHorn(position);
        }

        private void PlayHorn(Vector3 position)
        {
            var service = ResolveService();
            if (service == null || _library == null) return;
            var cue = _library.Get(SfxCueKind.CarHorn);
            if (cue != null) service.Play(cue, position, TagHorn);
        }

        private void OnVehicleCrash(Vector3 position, float intensity01)
        {
            if (intensity01 <= 0f) return;
            var service = ResolveService();
            if (service == null || _library == null) return;
            var cue = _library.Get(SfxCueKind.VehicleCrash);
            if (cue != null) service.Play(cue, position, TagCrash, intensity01);
        }

        private static bool GameplayActive()
        {
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }
    }
}
