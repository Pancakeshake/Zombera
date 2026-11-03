using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.Vfx;
using Zombera.World.Crowd;

namespace Zombera.Audio
{
    /// <summary>
    ///     Footsteps from locomotion distance for squad units, survivors, the player, zombies and street
    ///     civilians. Accumulates <c>speed * dt</c> per instance id, emits when a stride is crossed and
    ///     raycasts the surface once per emitted step (never per poll). Zombies share the active-zombie
    ///     snapshot with the vocal tracker; civilians come from the crowd system's bound snapshot.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Sfx Footstep Tracker")]
    public sealed class SfxFootstepTracker : MonoBehaviour
    {
        private const int CandidateCapacity = 384;
        private const int PickedCapacity = 64;
        private const int HitCapacity = 8;
        private const int CivilianCapacity = 64;
        private const int CandidateUnit = 0;
        private const int CandidateZombie = 1;
        private const int CandidateCivilian = 2;

        [SerializeField] [Min(1f)] private float _pollHz = 20f;
        [SerializeField] [Min(0f)] private float _radius = 25f;
        [SerializeField] [Min(1)] private int _maxTracked = 16;
        [SerializeField] [Min(0.05f)] private float _humanStrideMeters = 0.75f;
        [SerializeField] [Min(0.05f)] private float _zombieStrideMeters = 0.6f;
        [SerializeField] [Min(0f)] private float _minSpeed = 0.3f;
        [SerializeField] private LayerMask _groundMask = ~0;
        [SerializeField] private SfxService _service;
        [SerializeField] private SfxCueLibrary _library;
        [SerializeField] private Transform _listener;

        private readonly SfxCandidate[] _candidates = new SfxCandidate[CandidateCapacity];
        private readonly int[] _picked = new int[PickedCapacity];
        private readonly RaycastHit[] _hits = new RaycastHit[HitCapacity];
        private readonly List<Unit> _units = new(64);
        private readonly CivilianSnapshot[] _civilians = new CivilianSnapshot[CivilianCapacity];
        private SfxStrideAccumulator _strides;
        private float _nextPollTime;
        private float _nextListenerResolveTime;
        private float _lastPollTime;
        private bool _hasPolled;

        private void Awake()
        {
            _strides = new SfxStrideAccumulator(Mathf.Max(1, _maxTracked));
        }

        private void OnDisable()
        {
            _strides?.Clear();
            _hasPolled = false;
        }

        private void Update()
        {
            if (!GameplayActive()) return;
            var now = Time.time;
            if (now < _nextPollTime) return;
            var interval = 1f / Mathf.Max(1f, _pollHz);
            _nextPollTime = now + interval;
            ResolveListener(now);
            var deltaTime = _hasPolled ? Mathf.Clamp(now - _lastPollTime, 0f, 0.25f) : interval;
            _lastPollTime = now;
            _hasPolled = true;
            if (deltaTime <= 0f) return;
            Poll(deltaTime);
        }

        private void ResolveListener(float now)
        {
            if (_listener != null || now < _nextListenerResolveTime) return;
            _nextListenerResolveTime = now + 1f;
            var listener = FindFirstObjectByType<AudioListener>();
            if (listener != null) _listener = listener.transform;
        }

        private void Poll(float deltaTime)
        {
            var listenerPosition = _listener != null ? _listener.position : transform.position;
            var candidateCount = FillCandidates(listenerPosition);
            var maxTracked = Mathf.Clamp(_maxTracked, 0, _picked.Length);
            var picked = SfxNearestSelector.Select(listenerPosition, _candidates, candidateCount, maxTracked, _picked);
            _strides.BeginPoll();
            for (var i = 0; i < picked; i++)
                EvaluateCandidate(_candidates[_picked[i]], deltaTime);
            _strides.EvictUnseen();
        }

        private int FillCandidates(Vector3 listenerPosition)
        {
            var count = FillUnits(listenerPosition, 0);
            count = FillZombies(listenerPosition, count);
            return FillCivilians(listenerPosition, count);
        }

        private int FillUnits(Vector3 listenerPosition, int count)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return count;
            manager.GetAllActiveUnits(_units);
            var radiusSqr = _radius * _radius;
            for (var i = 0; i < _units.Count && count < _candidates.Length; i++)
            {
                var unit = _units[i];
                if (unit == null || unit.Role == UnitRole.Zombie || unit.Controller == null) continue;
                var position = unit.transform.position;
                if ((position - listenerPosition).sqrMagnitude > radiusSqr) continue;
                _candidates[count++] = new SfxCandidate(unit.GetInstanceID(), position, i, CandidateUnit);
            }

            return count;
        }

        private int FillZombies(Vector3 listenerPosition, int count)
        {
            var zombies = SfxZombieQuery.Get();
            var radiusSqr = _radius * _radius;
            for (var i = 0; i < zombies.Count && count < _candidates.Length; i++)
            {
                var zombie = zombies[i];
                if (zombie == null || zombie.Controller == null) continue;
                var position = zombie.transform.position;
                if ((position - listenerPosition).sqrMagnitude > radiusSqr) continue;
                _candidates[count++] = new SfxCandidate(zombie.GetInstanceID(), position, i, CandidateZombie);
            }

            return count;
        }

        private int FillCivilians(Vector3 listenerPosition, int count)
        {
            var crowd = CivilianCrowdSystem.Active;
            if (crowd == null) return count;
            var radiusSqr = _radius * _radius;
            var stored = 0;
            var total = crowd.ActiveCivilianCount;
            for (var i = 0; i < total && count < _candidates.Length && stored < _civilians.Length; i++)
            {
                if (!crowd.TryGetActiveCivilian(i, out var civilian)) continue;
                if (civilian.Transform == null) continue;
                var idle = civilian.Gait == CivilianGait.Idle;
                if (!SfxFootstepFilter.IsAudible(idle, civilian.SpeedMetersPerSecond, _minSpeed)) continue;
                var position = civilian.Transform.position;
                if ((position - listenerPosition).sqrMagnitude > radiusSqr) continue;
                _civilians[stored] = civilian;
                _candidates[count++] = new SfxCandidate(civilian.Id, position, stored, CandidateCivilian);
                stored++;
            }

            return count;
        }

        private void EvaluateCandidate(SfxCandidate candidate, float deltaTime)
        {
            if (!TryResolveSpeed(candidate, out var speed)) return;
            if (!SfxFootstepFilter.IsAudible(false, speed, _minSpeed))
            {
                _strides.Reset(candidate.Id);
                return;
            }

            var stride = candidate.Kind == CandidateZombie ? _zombieStrideMeters : _humanStrideMeters;
            if (!_strides.Accumulate(candidate.Id, speed * deltaTime, stride)) return;

            var surface = ResolveSurface(candidate.Position, out var groundPoint, out var ground);
            var kind = candidate.Kind == CandidateZombie
                ? SfxCueKind.FootstepZombie
                : SfxSurfaceClassifier.KindFor(surface);
            Emit(kind, surface, candidate.Position, groundPoint, ground, candidate.Kind == CandidateZombie);
        }

        private bool TryResolveSpeed(SfxCandidate candidate, out float speed)
        {
            if (candidate.Kind == CandidateCivilian)
            {
                speed = 0f;
                if (candidate.Payload < 0 || candidate.Payload >= _civilians.Length) return false;
                speed = _civilians[candidate.Payload].SpeedMetersPerSecond;
                return true;
            }

            var controller = ResolveController(candidate);
            speed = controller != null ? controller.WorldVelocity.magnitude : 0f;
            return controller != null;
        }

        private UnitController ResolveController(SfxCandidate candidate)
        {
            if (candidate.Kind == CandidateZombie)
            {
                var zombies = SfxZombieQuery.Get();
                if (candidate.Payload < 0 || candidate.Payload >= zombies.Count) return null;
                return zombies[candidate.Payload] != null ? zombies[candidate.Payload].Controller : null;
            }

            if (candidate.Payload < 0 || candidate.Payload >= _units.Count) return null;
            return _units[candidate.Payload] != null ? _units[candidate.Payload].Controller : null;
        }

        private SfxSurface ResolveSurface(Vector3 position, out Vector3 groundPoint, out Collider ground)
        {
            var flags = SfxSurfaceFlags.None;
            var origin = position + Vector3.up * 0.1f;
            var hitCount = Physics.RaycastNonAlloc(origin, Vector3.down, _hits, 1.5f, _groundMask,
                QueryTriggerInteraction.Ignore);
            var hasHit = false;
            var terrain = false;
            var closest = float.MaxValue;
            groundPoint = position;
            ground = null;
            for (var i = 0; i < hitCount; i++)
            {
                if (_hits[i].distance >= closest) continue;
                closest = _hits[i].distance;
                groundPoint = _hits[i].point;
                ground = _hits[i].collider;
                terrain = ground is TerrainCollider;
                hasHit = true;
            }

            if (terrain) flags |= SfxSurfaceFlags.Terrain;
            if (!terrain && HouseRegistry.TryGetHouseAt(hasHit ? groundPoint : position, out _))
                flags |= SfxSurfaceFlags.HouseInterior;
            return SfxSurfaceClassifier.Classify(flags);
        }

        private void Emit(SfxCueKind kind, SfxSurface surface, Vector3 position, Vector3 groundPoint,
            Collider ground, bool zombie)
        {
            var service = _service != null ? _service : SfxService.Instance;
            if (service == null || _library == null) return;
            var cue = _library.Get(kind);
            if (cue == null) return;
            service.Play(cue, position, SfxSurfaceClassifier.TagFor(surface));
            NotifyFootstep(groundPoint, ground, zombie);
        }

        /// <summary>The ray already found the contact, so VFX gets it without a second cast; no listener = no call.</summary>
        private static void NotifyFootstep(Vector3 point, Collider ground, bool zombie)
        {
            var listener = VfxService.FootstepListener;
            if (listener != null) listener.OnFootstep(point, ground, zombie);
        }

        private static bool GameplayActive()
        {
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }
    }
}
