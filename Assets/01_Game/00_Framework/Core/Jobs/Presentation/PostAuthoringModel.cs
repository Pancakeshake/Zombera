// Ground-click authoring model for guard posts and patrol routes: a small, Unity-free state machine
// that collects points and turns them into the same GuardPost / PatrolRoute the board posts.
using System;
using System.Collections.Generic;
using Zombera.Jobs.Handlers;

namespace Zombera.Jobs.Presentation
{
    public enum PostAuthoringMode
    {
        None = 0,
        PlacingGuard = 1,
        DrawingPatrol = 2
    }

    /// <summary>
    ///     Click-to-author state: begin a mode, add ground points, undo, cancel, finish. A guard post
    ///     needs exactly one point; a patrol needs 2..12. Nothing here touches Unity or the board, so the
    ///     UI can preview every click without committing until Finish succeeds.
    /// </summary>
    public sealed class PostAuthoringModel
    {
        public const float DefaultGuardRadiusMeters = 8f;
        public const float DefaultGuardFacingDegrees = 0f;
        public const int DefaultGuardMaxWorkers = 1;

        public const float DefaultPatrolDwellMinutes = 2f;
        public const int DefaultPatrolMaxWorkers = 1;
        public const bool DefaultPatrolClosed = false;

        public const int MinPatrolWaypoints = 2;
        public const int MaxPatrolWaypoints = PatrolRoute.MaxWaypoints;
        public const int MaxGuardPoints = 1;

        private readonly List<JobVec2> _points = new();

        /// <summary>Raised after every state change so a preview can redraw; never raised per frame.</summary>
        public event Action Changed;

        public PostAuthoringMode Mode { get; private set; }

        public bool IsAuthoring => Mode != PostAuthoringMode.None;

        public int PointCount => _points.Count;

        public bool CanFinish
        {
            get
            {
                switch (Mode)
                {
                    case PostAuthoringMode.PlacingGuard:
                        return _points.Count == MaxGuardPoints;
                    case PostAuthoringMode.DrawingPatrol:
                        return _points.Count >= MinPatrolWaypoints && _points.Count <= MaxPatrolWaypoints;
                    default:
                        return false;
                }
            }
        }

        public JobVec2 PointAt(int index) =>
            (uint)index < (uint)_points.Count ? _points[index] : JobVec2.Zero;

        public bool Begin(PostAuthoringMode mode)
        {
            if (mode == PostAuthoringMode.None)
            {
                return false;
            }

            Mode = mode;
            _points.Clear();
            Changed?.Invoke();
            return true;
        }

        // Refuses a point that the mode cannot hold: a second guard point or a 13th patrol waypoint.
        public bool AddPoint(float x, float z)
        {
            if (Mode == PostAuthoringMode.None || !IsFinite(x) || !IsFinite(z))
            {
                return false;
            }

            if (Mode == PostAuthoringMode.PlacingGuard && _points.Count >= MaxGuardPoints)
            {
                return false;
            }

            if (Mode == PostAuthoringMode.DrawingPatrol && _points.Count >= MaxPatrolWaypoints)
            {
                return false;
            }

            _points.Add(new JobVec2(x, z));
            Changed?.Invoke();
            return true;
        }

        public bool UndoLast()
        {
            if (_points.Count == 0)
            {
                return false;
            }

            _points.RemoveAt(_points.Count - 1);
            Changed?.Invoke();
            return true;
        }

        public void Cancel()
        {
            if (Mode == PostAuthoringMode.None && _points.Count == 0)
            {
                return;
            }

            Reset();
            Changed?.Invoke();
        }

        // One entry point for a UI that does not know the mode at the call site; exactly one output is set.
        public bool Finish(long id, out GuardPost post, out PatrolRoute route)
        {
            post = default;
            route = null;
            if (Mode == PostAuthoringMode.PlacingGuard)
            {
                return TryFinishGuard(id, out post);
            }

            return Mode == PostAuthoringMode.DrawingPatrol && TryFinishPatrol(id, out route);
        }

        public bool TryFinishGuard(long id, out GuardPost post)
        {
            post = default;
            if (Mode != PostAuthoringMode.PlacingGuard || id <= 0L || _points.Count != MaxGuardPoints)
            {
                return false;
            }

            var point = _points[0];
            if (!GuardPost.TryCreate(
                    id,
                    point.X,
                    point.Z,
                    DefaultGuardRadiusMeters,
                    DefaultGuardFacingDegrees,
                    DefaultGuardMaxWorkers,
                    out post))
            {
                return false;
            }

            Reset();
            Changed?.Invoke();
            return true;
        }

        public bool TryFinishPatrol(long id, out PatrolRoute route)
        {
            route = null;
            if (Mode != PostAuthoringMode.DrawingPatrol || id <= 0L || !CanFinish)
            {
                return false;
            }

            var waypoints = BuildWaypoints();
            if (!PatrolRoute.TryCreate(
                    id,
                    waypoints,
                    DefaultPatrolClosed,
                    DefaultPatrolMaxWorkers,
                    out route))
            {
                return false;
            }

            Reset();
            Changed?.Invoke();
            return true;
        }

        private PatrolWaypoint[] BuildWaypoints()
        {
            var waypoints = new PatrolWaypoint[_points.Count];
            for (var i = 0; i < waypoints.Length; i++)
            {
                waypoints[i] = new PatrolWaypoint(_points[i], DefaultPatrolDwellMinutes);
            }

            return waypoints;
        }

        private void Reset()
        {
            Mode = PostAuthoringMode.None;
            _points.Clear();
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
