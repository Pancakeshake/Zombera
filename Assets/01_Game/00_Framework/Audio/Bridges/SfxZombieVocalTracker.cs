using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI;
using Zombera.Core;

namespace Zombera.Audio
{
    /// <summary>
    ///     Ambient zombie groans. Polls at a low rate, voices only the nearest few zombies inside the radius and
    ///     keys every cooldown on the zombie's instance id, so a pooled zombie that leaves and returns starts a
    ///     fresh timer. Chase uses the shorter interval.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Sfx Zombie Vocal Tracker")]
    public sealed class SfxZombieVocalTracker : MonoBehaviour
    {
        private const int TimerCapacity = 64;
        private const int CandidateCapacity = 320;
        private const string TagGroan = "zombie.groan";

        [SerializeField] [Min(1f)] private float _pollHz = 4f;
        [SerializeField] [Min(0)] private int _maxVoicedZombies = 6;
        [SerializeField] [Min(0f)] private float _radius = 30f;
        [SerializeField] [Min(0.1f)] private float _idleIntervalMin = 8f;
        [SerializeField] [Min(0.1f)] private float _idleIntervalMax = 18f;
        [SerializeField] [Min(0.1f)] private float _chaseIntervalMin = 3f;
        [SerializeField] [Min(0.1f)] private float _chaseIntervalMax = 7f;
        [SerializeField] private SfxService _service;
        [SerializeField] private SfxCueLibrary _library;
        [SerializeField] private Transform _listener;

        private readonly SfxCandidate[] _candidates = new SfxCandidate[CandidateCapacity];
        private readonly int[] _picked = new int[TimerCapacity];
        private SfxInstanceTimerTable _timers;
        private System.Random _random;
        private float _nextPollTime;
        private float _nextListenerResolveTime;

        private void Awake()
        {
            _timers = new SfxInstanceTimerTable(TimerCapacity);
            _random = new System.Random();
        }

        private void OnDisable()
        {
            _timers?.Clear();
        }

        private void Update()
        {
            if (!GameplayActive()) return;
            var now = Time.time;
            if (now < _nextPollTime) return;
            _nextPollTime = now + 1f / Mathf.Max(1f, _pollHz);
            ResolveListener(now);
            Poll(now);
        }

        private void ResolveListener(float now)
        {
            if (_listener != null || now < _nextListenerResolveTime) return;
            _nextListenerResolveTime = now + 1f;
            var listener = FindFirstObjectByType<AudioListener>();
            if (listener != null) _listener = listener.transform;
        }

        private void Poll(float now)
        {
            var listenerPosition = _listener != null ? _listener.position : transform.position;
            var zombies = SfxZombieQuery.Get();
            var candidateCount = FillCandidates(zombies, listenerPosition);
            var maxVoiced = Mathf.Clamp(_maxVoicedZombies, 0, _picked.Length);
            var picked = SfxNearestSelector.Select(listenerPosition, _candidates, candidateCount, maxVoiced, _picked);

            var service = _service != null ? _service : SfxService.Instance;
            var cue = _library != null ? _library.Get(SfxCueKind.ZombieGroan) : null;
            _timers.BeginPoll();
            for (var i = 0; i < picked; i++)
                ProcessCandidate(_candidates[_picked[i]], zombies, now, service, cue);
            _timers.EvictUnseen();
        }

        private void ProcessCandidate(SfxCandidate candidate, List<ZombieController> zombies, float now,
            SfxService service, SfxCue cue)
        {
            var zombie = zombies[candidate.Payload];
            if (zombie == null) return;

            var chase = zombie.StateMachine != null && zombie.StateMachine.CurrentState == ZombieState.Chase;
            var minimum = chase ? _chaseIntervalMin : _idleIntervalMin;
            var maximum = chase ? _chaseIntervalMax : _idleIntervalMax;
            if (!_timers.TryTouch(candidate.Id, out var dueTime))
            {
                _timers.Set(candidate.Id, now + NextInterval(minimum, maximum));
                return;
            }

            if (now < dueTime) return;
            if (service != null && cue != null) service.Play(cue, candidate.Position, TagGroan);
            _timers.Set(candidate.Id, now + NextInterval(minimum, maximum));
        }

        private int FillCandidates(List<ZombieController> zombies, Vector3 listenerPosition)
        {
            var radiusSqr = _radius * _radius;
            var count = 0;
            for (var i = 0; i < zombies.Count && count < _candidates.Length; i++)
            {
                var zombie = zombies[i];
                if (zombie == null) continue;
                var position = zombie.transform.position;
                if ((position - listenerPosition).sqrMagnitude > radiusSqr) continue;
                _candidates[count++] = new SfxCandidate(zombie.GetInstanceID(), position, i, 0);
            }

            return count;
        }

        private float NextInterval(float minimum, float maximum)
        {
            var low = Mathf.Max(0.1f, Mathf.Min(minimum, maximum));
            var high = Mathf.Max(low, Mathf.Max(minimum, maximum));
            return Mathf.Lerp(low, high, (float)_random.NextDouble());
        }

        private static bool GameplayActive()
        {
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }
    }
}
