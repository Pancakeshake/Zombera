using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Systems;

namespace Zombera.World.GameSim
{
    /// <summary>Wanders the player unit on the NavMesh; combat is left to its SquadAutoEngage.</summary>
    public sealed class GameSimPlayerDriver : MonoBehaviour
    {
        private const float DecisionSeconds = 0.5f;
        private const float MinDistanceMeters = 30f;
        private const float MaxDistanceMeters = 120f;
        private const float SampleRadiusMeters = 10f;
        private const float ArrivalMeters = 2f;
        private const float StuckMoveMeters = 1f;
        private const float StuckSeconds = 8f;
        private const float StoppedGraceSeconds = 2f;

        private readonly System.Random _random = new(1);

        private Unit _unit;
        private UnitController _controller;
        private Vector3 _destination;
        private Vector3 _lastPosition;
        private float _nextDecisionAt;
        private float _moveIssuedAt;
        private float _stuckSeconds;
        private bool _hasDestination;
        private bool _logged;

        public void Initialize(Unit unit)
        {
            _unit = unit;
            _controller = unit.Controller != null ? unit.Controller : unit.GetComponent<UnitController>();
            _lastPosition = transform.position;
            _nextDecisionAt = Time.time + DecisionSeconds;
        }

        private void Update()
        {
            if (_unit == null || !_unit.IsAlive || _controller == null) return;
            if (Time.time < _nextDecisionAt) return;

            _nextDecisionAt = Time.time + DecisionSeconds;
            TickDecision();
        }

        private void TickDecision()
        {
            LogModeOnce();

            // The player's own auto-engage owns movement and attacks while it has a target.
            if (_unit.Combat != null && _unit.Combat.MarkedTarget != null)
            {
                _stuckSeconds = 0f;
                _lastPosition = transform.position;
                return;
            }

            var position = transform.position;
            var moved = (position - _lastPosition).magnitude;
            _lastPosition = position;

            if (!_hasDestination)
            {
                PickDestination();
                return;
            }

            if ((position - _destination).sqrMagnitude <= ArrivalMeters * ArrivalMeters)
            {
                PickDestination();
                return;
            }

            if (!_controller.IsMoving && Time.time - _moveIssuedAt >= StoppedGraceSeconds)
            {
                PickDestination();
                return;
            }

            _stuckSeconds = moved < StuckMoveMeters ? _stuckSeconds + DecisionSeconds : 0f;
            if (_stuckSeconds < StuckSeconds) return;

            PickDestination();
        }

        private void PickDestination()
        {
            _hasDestination = false;

            var angle = (float)(_random.NextDouble() * Mathf.PI * 2d);
            var distance = MinDistanceMeters +
                           (float)_random.NextDouble() * (MaxDistanceMeters - MinDistanceMeters);
            var candidate = transform.position + new Vector3(Mathf.Cos(angle) * distance, 0f,
                Mathf.Sin(angle) * distance);

            if (!NavMesh.SamplePosition(candidate, out var hit, SampleRadiusMeters, NavMesh.AllAreas)) return;

            _destination = hit.position;
            _hasDestination = true;
            _stuckSeconds = 0f;
            _moveIssuedAt = Time.time;
            _controller.MoveTo(_destination);
        }

        private void LogModeOnce()
        {
            if (_logged) return;
            _logged = true;

            var autoEngage = _unit.GetComponent<SquadAutoEngage>() != null;
            Debug.Log("[GameSim] player AI wanders; fights via SquadAutoEngage=" + autoEngage + ".");
        }
    }
}
