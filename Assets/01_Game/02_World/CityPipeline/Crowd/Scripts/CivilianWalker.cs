using System;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>Per-civilian tuning copied from the crowd system's serialized configuration.</summary>
    public struct CivilianWalkSettings
    {
        /// <summary>Slowest seeded walk cruise speed, in m/s.</summary>
        public float SpeedMinMetersPerSecond;

        /// <summary>Fastest seeded walk cruise speed, in m/s.</summary>
        public float SpeedMaxMetersPerSecond;

        /// <summary>Slowest seeded run cruise speed, in m/s. Used only while <c>IsFleeing</c> is set.</summary>
        public float RunSpeedMinMetersPerSecond;

        /// <summary>Fastest seeded run cruise speed, in m/s. Used only while <c>IsFleeing</c> is set.</summary>
        public float RunSpeedMaxMetersPerSecond;

        /// <summary>Seconds a civilian takes to reach its cruise speed (and to change gait).</summary>
        public float AccelerationSeconds;

        public float IdlePauseChancePerSecond;
        public float IdlePauseMinSeconds;
        public float IdlePauseMaxSeconds;
        public float HeightSampleIntervalSeconds;
        public float SurfaceLiftMeters;
        public float TurnDegreesPerSecond;
    }

    /// <summary>
    ///     Walks one sidewalk path, takes a random corner link at each end, turns around at a dead
    ///     end and pauses occasionally. Pure logic: the only Unity types used are math structs.
    /// </summary>
    /// <remarks>
    ///     Heights come from a caller-supplied sampler (the same ground source the parked-car
    ///     placer uses) plus the sidewalk lift, refreshed at most every
    ///     <see cref="CivilianWalkSettings.HeightSampleIntervalSeconds" /> so a crowd does not
    ///     raycast or scan terrains every frame.
    /// </remarks>
    public sealed partial class CivilianWalker
    {
        private const float MinimumHeightSampleIntervalSeconds = 0.05f;
        private const float MinimumSpeedMetersPerSecond = 0.05f;
        private const int MaxStepsPerTick = 8;
        private const float DefaultWalkSpeedMinMetersPerSecond = 1.2f;
        private const float DefaultWalkSpeedMaxMetersPerSecond = 1.5f;
        private const float DefaultRunSpeedMinMetersPerSecond = 3.0f;
        private const float DefaultRunSpeedMaxMetersPerSecond = 3.8f;
        private const float DefaultAccelerationSeconds = 0.5f;

        /// <summary>A hold turns its civilian 180° in this many seconds.</summary>
        private const float HoldTurnAroundSeconds = 0.3f;

        private const float HoldTurnDegreesPerSecond = 180f / HoldTurnAroundSeconds;

        private readonly SidewalkGraph _graph;
        private readonly Func<Vector2, float> _sampleGroundHeight;
        private readonly CivilianWalkSettings _settings;
        private readonly System.Random _rng;
        private readonly float _walkSpeed;
        private readonly float _runSpeed;
        private readonly float _accelerationSeconds;

        private int _pathIndex;
        private int _direction;
        private int _targetIndex;
        private int _pendingPath = -1;
        private bool _pendingEnd;
        private bool _hasLinkTarget;
        private Vector2 _linkTarget;
        private Vector2 _position;
        private Vector2 _lastMoveDirection;
        private float _yawDegrees;
        private float _y;
        private float _pauseRemaining;
        private float _pauseRollAccumulator;
        private float _heightRefreshRemaining;
        private float _speed01;
        private float _currentSpeed;
        private float _stepSpeed;
        private bool _isFleeing;
        private bool _held;

        public CivilianWalker(
            SidewalkGraph graph,
            int pathIndex,
            int pointIndex,
            int direction,
            CivilianWalkSettings settings,
            System.Random rng,
            Func<Vector2, float> sampleGroundHeight)
            : this(graph, ToSpawnPoint(graph, pathIndex, pointIndex), direction, settings, rng,
                sampleGroundHeight)
        {
        }

        /// <summary>
        ///     Starts on a precomputed spawn point sampled inside a sidewalk segment (the crowd's normal
        ///     path). The walker targets the segment's next vertex in its walking direction.
        /// </summary>
        public CivilianWalker(
            SidewalkGraph graph,
            in SidewalkSpawnPoint spawn,
            int direction,
            CivilianWalkSettings settings,
            System.Random rng,
            Func<Vector2, float> sampleGroundHeight)
        {
            if (graph == null || graph.PathCount == 0)
                throw new ArgumentException("A sidewalk graph with at least one path is required.", nameof(graph));

            _graph = graph;
            _settings = settings;
            _rng = rng ?? new System.Random(0);
            _sampleGroundHeight = sampleGroundHeight;
            _pathIndex = Mathf.Clamp(spawn.PathIndex, 0, graph.PathCount - 1);
            _direction = direction < 0 ? -1 : 1;

            var path = graph.GetPath(_pathIndex);
            var segment = Mathf.Clamp(spawn.SegmentIndex, 0, Mathf.Max(0, path.LastIndex - 1));
            _position = spawn.IsValid && spawn.PathIndex == _pathIndex
                ? spawn.Position
                : path.PointAt(0);
            _targetIndex = _direction > 0 ? segment + 1 : segment;
            _targetIndex = Mathf.Clamp(_targetIndex, 0, path.LastIndex);

            var speedMin = ResolveMin(settings.SpeedMinMetersPerSecond, DefaultWalkSpeedMinMetersPerSecond);
            var speedMax = ResolveMax(settings.SpeedMaxMetersPerSecond, speedMin, DefaultWalkSpeedMaxMetersPerSecond);
            _walkSpeed = Mathf.Lerp(speedMin, speedMax, (float)_rng.NextDouble());

            var runMin = ResolveMin(settings.RunSpeedMinMetersPerSecond, DefaultRunSpeedMinMetersPerSecond);
            var runMax = ResolveMax(settings.RunSpeedMaxMetersPerSecond, runMin, DefaultRunSpeedMaxMetersPerSecond);
            _runSpeed = Mathf.Lerp(runMin, runMax, (float)_rng.NextDouble());

            _accelerationSeconds = settings.AccelerationSeconds > 0f
                ? Mathf.Max(MinimumSpeedMetersPerSecond, settings.AccelerationSeconds)
                : DefaultAccelerationSeconds;

            _lastMoveDirection = InitialDirection(path);
            _yawDegrees = Yaw(_lastMoveDirection);
            _y = SampleGroundY();
            _heightRefreshRemaining = HeightInterval();
        }

        private static float ResolveMin(float configured, float fallback)
        {
            return configured > 0f ? Mathf.Max(MinimumSpeedMetersPerSecond, configured) : fallback;
        }

        private static float ResolveMax(float configured, float min, float fallback)
        {
            return configured > 0f ? Mathf.Max(min, configured) : Mathf.Max(min, fallback);
        }

        private static SidewalkSpawnPoint ToSpawnPoint(SidewalkGraph graph, int pathIndex, int pointIndex)
        {
            if (graph == null || graph.PathCount == 0) return default;
            var clampedPath = Mathf.Clamp(pathIndex, 0, graph.PathCount - 1);
            var path = graph.GetPath(clampedPath);
            var clampedPoint = Mathf.Clamp(pointIndex, 0, path.LastIndex);
            var segment = Mathf.Clamp(clampedPoint, 0, Mathf.Max(0, path.LastIndex - 1));
            return new SidewalkSpawnPoint(clampedPath, segment, path.PointAt(clampedPoint));
        }

        /// <summary>World position, including the sampled ground height plus sidewalk lift.</summary>
        public Vector3 Position => new(_position.x, _y, _position.y);

        /// <summary>Facing in degrees around Y (0 = world +Z), smoothed per tick.</summary>
        public float HeadingDegrees => _yawDegrees;

        /// <summary>0 while paused, 1 while walking; drives the animator's locomotion blend.</summary>
        public float Speed01 => _speed01;

        public bool IsPaused => _pauseRemaining > 0f;
        public int CurrentPathIndex => _pathIndex;
        public int Direction => _direction;

        /// <summary>Actual ground speed including the acceleration ramp; 0 while paused.</summary>
        public float SpeedMetersPerSecond => _currentSpeed;

        /// <summary>Target speed of the current gait: 0 idle, the seeded walk or run speed otherwise.</summary>
        public float CruiseSpeedMetersPerSecond => Gait == CivilianGait.Idle
            ? 0f
            : (IsFleeing ? _runSpeed : _walkSpeed);

        /// <summary>Idle while paused or held, Run while either flee source is active, Walk otherwise.</summary>
        public CivilianGait Gait => IsPaused || _held
            ? CivilianGait.Idle
            : (IsFleeing ? CivilianGait.Run : CivilianGait.Walk);

        /// <summary>Stealth/dialogue flee OR the threat-owned flee; see <see cref="IsThreatFleeing"/>.</summary>
        public bool IsFleeing => _isFleeing || _threatFleeing;

        public void SetFleeing(bool fleeing) => _isFleeing = fleeing;

        /// <summary>True while an NPC interaction freezes this walker for a hold.</summary>
        public bool IsHeld => _held;

        /// <summary>
        ///     Freezes the walker in place: <see cref="Tick" /> returns immediately, the animator reads Idle and
        ///     the pause timer is cleared so a Resume starts walking instead of finishing an old pause.
        /// </summary>
        public void SetHeld(bool held)
        {
            _held = held;
            if (!held) return;

            _pauseRemaining = 0f;
            _speed01 = 0f;
            _currentSpeed = 0f;
            _stepSpeed = 0f;
        }

        /// <summary>
        ///     Turns a held walker toward a world point at the hold's 180°-in-0.3 s rate, so the facing is
        ///     smoothed instead of snapping.
        /// </summary>
        public void FaceTowards(Vector3 target, float deltaTime)
        {
            var dx = target.x - Position.x;
            var dz = target.z - Position.z;
            if (dx * dx + dz * dz < 0.000001f) return;

            var targetYaw = Yaw(new Vector2(dx, dz));
            _yawDegrees = Mathf.MoveTowardsAngle(_yawDegrees, targetYaw,
                HoldTurnDegreesPerSecond * deltaTime);
        }

        /// <summary>Snaps the facing straight away from a world point; used when a hold releases into a run.</summary>
        public void FaceAwayFrom(Vector3 point)
        {
            var dx = Position.x - point.x;
            var dz = Position.z - point.z;
            if (dx * dx + dz * dz < 0.000001f) return;

            var away = new Vector2(dx, dz).normalized;
            _yawDegrees = Yaw(away);
            _lastMoveDirection = away;
        }

        /// <summary>True while stepping across a corner link to the next path.</summary>
        public bool IsCrossingLink => _hasLinkTarget;

        public void Tick(float deltaTime)
        {
            if (_held || deltaTime <= 0f) return;

            if (_pauseRemaining > 0f)
            {
                _pauseRemaining = Mathf.Max(0f, _pauseRemaining - deltaTime);
                _speed01 = 0f;
                _currentSpeed = 0f;
                _stepSpeed = 0f;
                RefreshHeight(deltaTime);
                return;
            }

            var start = _position;
            if (_threatFleeing) ReverseAwayFromThreat();
            AdvanceSpeed(deltaTime);
            var budget = _stepSpeed * deltaTime;
            for (var step = 0; step < MaxStepsPerTick && budget > 0f; step++)
            {
                if (!HasTarget())
                {
                    ResolvePathEnd();
                    continue;
                }

                var delta = TargetPosition() - _position;
                var distance = delta.magnitude;
                if (distance > 0.0001f) _lastMoveDirection = delta / distance;

                if (distance > budget)
                {
                    _position += _lastMoveDirection * budget;
                    budget = 0f;
                    break;
                }

                _position += delta;
                budget -= distance;

                if (_hasLinkTarget) EnterLinkedPath();
                else _targetIndex += _direction;
            }

            UpdateYaw(deltaTime);
            _speed01 = (_position - start).sqrMagnitude > 0.000001f ? 1f : 0f;
            RollForPause(deltaTime);
            RefreshHeight(deltaTime);
        }

        /// <summary>
        ///     Ramps the ground speed towards the current gait over <see cref="CivilianWalkSettings" />'s
        ///     acceleration window. The distance step uses the average of the tick's start and end speed,
        ///     so a long frame cannot teleport through the ramp and the gait change reads smoothly.
        /// </summary>
        private void AdvanceSpeed(float deltaTime)
        {
            var target = IsFleeing ? _runSpeed : _walkSpeed;
            var gaitSpan = Mathf.Max(_walkSpeed, Mathf.Max(MinimumSpeedMetersPerSecond, _runSpeed - _walkSpeed));
            var rate = gaitSpan / _accelerationSeconds;

            var previous = _currentSpeed;
            _currentSpeed = Mathf.MoveTowards(previous, target, rate * deltaTime);
            _stepSpeed = (previous + _currentSpeed) * 0.5f;
        }

        private bool HasTarget()
        {
            if (_hasLinkTarget) return true;
            return _targetIndex >= 0 && _targetIndex <= _graph.GetPath(_pathIndex).LastIndex;
        }

        private Vector2 TargetPosition() => _hasLinkTarget ? _linkTarget : _graph.GetPath(_pathIndex).PointAt(_targetIndex);

        private void ResolvePathEnd()
        {
            var path = _graph.GetPath(_pathIndex);
            var links = path.LinksAt(_direction > 0);

            if (links.Length > 0)
            {
                var link = _threatFleeing ? ChooseAwayLink(links) : links[_rng.Next(links.Length)];
                _pendingPath = link.TargetPath;
                _pendingEnd = link.TargetIsEnd;
                _linkTarget = _graph.GetPath(_pendingPath).EndpointAt(_pendingEnd);
                _hasLinkTarget = true;
                return;
            }

            // Dead end: turn around and head back along the same path.
            _direction = -_direction;
            _targetIndex = _direction > 0 ? Mathf.Min(1, path.LastIndex) : Mathf.Max(0, path.LastIndex - 1);
        }

        private void EnterLinkedPath()
        {
            _pathIndex = _pendingPath;
            _pendingPath = -1;
            _hasLinkTarget = false;

            var path = _graph.GetPath(_pathIndex);
            _direction = _pendingEnd ? -1 : 1;
            _targetIndex = _pendingEnd ? Mathf.Max(0, path.LastIndex - 1) : Mathf.Min(1, path.LastIndex);
            _position = path.EndpointAt(_pendingEnd);
        }

        private Vector2 InitialDirection(SidewalkPath path)
        {
            var along = path.PointAt(path.LastIndex) - path.PointAt(0);
            if (along.sqrMagnitude < 0.000001f) return Vector2.up;
            return (_direction > 0 ? along : -along).normalized;
        }

        private void UpdateYaw(float deltaTime)
        {
            if (_lastMoveDirection.sqrMagnitude < 0.000001f) return;

            var targetYaw = Yaw(_lastMoveDirection);
            var turn = Mathf.Max(0f, _settings.TurnDegreesPerSecond) * deltaTime;
            _yawDegrees = turn <= 0f ? targetYaw : Mathf.MoveTowardsAngle(_yawDegrees, targetYaw, turn);
        }

        private void RollForPause(float deltaTime)
        {
            if (_speed01 <= 0f || _settings.IdlePauseChancePerSecond <= 0f) return;

            _pauseRollAccumulator += deltaTime;
            var wholeSeconds = Mathf.FloorToInt(_pauseRollAccumulator);
            if (wholeSeconds <= 0) return;

            _pauseRollAccumulator -= wholeSeconds;
            for (var i = 0; i < wholeSeconds; i++)
            {
                if (_rng.NextDouble() >= _settings.IdlePauseChancePerSecond) continue;

                var pauseMin = Mathf.Max(0f, _settings.IdlePauseMinSeconds);
                var pauseMax = Mathf.Max(pauseMin, _settings.IdlePauseMaxSeconds);
                _pauseRemaining = Mathf.Lerp(pauseMin, pauseMax, (float)_rng.NextDouble());
                _speed01 = 0f;
                _currentSpeed = 0f;
                _stepSpeed = 0f;
                return;
            }
        }

        private void RefreshHeight(float deltaTime)
        {
            if (_sampleGroundHeight == null) return;

            _heightRefreshRemaining -= deltaTime;
            if (_heightRefreshRemaining > 0f) return;

            _heightRefreshRemaining = HeightInterval();
            _y = SampleGroundY();
        }

        private float SampleGroundY()
        {
            return _sampleGroundHeight != null ? _sampleGroundHeight(_position) + _settings.SurfaceLiftMeters : 0f;
        }

        private float HeightInterval()
        {
            return Mathf.Max(MinimumHeightSampleIntervalSeconds, _settings.HeightSampleIntervalSeconds);
        }

        private static float Yaw(Vector2 direction)
        {
            return Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
        }
    }
}
