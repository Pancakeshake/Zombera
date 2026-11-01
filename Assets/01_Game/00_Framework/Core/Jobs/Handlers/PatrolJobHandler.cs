// Patrol handler: walk -> dwell -> next. Closed routes wrap, open routes ping-pong. The cursor is kept
// per JobId (so an interrupt keeps it) and a fresh claim resumes at the waypoint nearest the worker.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs.Handlers
{
    public sealed class PatrolJobHandler : IJobWorkHandler
    {
        private readonly Dictionary<long, PatrolJobState> _jobs = new();
        private readonly Dictionary<long, PatrolWorker> _workers = new();

        public void Attach(JobId jobId, PatrolRoute route)
        {
            if (jobId.IsNone || route == null)
            {
                return;
            }

            if (!_jobs.TryGetValue(jobId.Value, out var state))
            {
                _jobs[jobId.Value] = new PatrolJobState { JobId = jobId.Value, Route = route };
                return;
            }

            state.Route = route;
            state.Cursor = ClampCursor(state.Cursor, route.WaypointCount);
        }

        public void Detach(JobId jobId)
        {
            if (jobId.IsNone)
            {
                return;
            }

            _jobs.Remove(jobId.Value);
            RemoveWorkersOf(jobId.Value);
        }

        public bool TryGetRoute(JobId jobId, out PatrolRoute route)
        {
            route = null;
            return !jobId.IsNone &&
                   _jobs.TryGetValue(jobId.Value, out var state) &&
                   (route = state.Route) != null;
        }

        public bool CanStart(in IJobWorker worker, in JobView job) => !job.Id.IsNone;

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            var state = StateFor(in job);
            var patrolWorker = WorkerFor(worker.WorkerId, in job);
            if (!patrolWorker.Attached)
            {
                AttachAtNearest(patrolWorker, state, worker.Position);
            }

            state.LegWork += dtWork > 0f ? dtWork : 0f;
            var dwell = state.Route.WaypointAt(state.Cursor).DwellMinutes;
            if (state.LegWork < dwell)
            {
                return WorkResult.Continue;
            }

            state.LegWork = 0f;
            state.Cursor = NextCursor(state);
            return WorkResult.Retarget;
        }

        public bool TryGetWorkPoint(
            in IJobWorker worker,
            in JobView job,
            out JobVec2 point,
            out float radius)
        {
            var state = StateFor(in job);
            var patrolWorker = WorkerFor(worker.WorkerId, in job);
            if (!patrolWorker.Attached)
            {
                AttachAtNearest(patrolWorker, state, worker.Position);
            }

            radius = PatrolRoute.ArrivalRadius;
            point = state.Route.WaypointAt(state.Cursor).Point;
            return true;
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            // Cursor and direction stay on the job; only the worker's attachment is dropped.
            _workers.Remove(worker.WorkerId);
        }

        public void OnCompleted(in JobView job)
        {
            _jobs.Remove(job.Id.Value);
            RemoveWorkersOf(job.Id.Value);
        }

        // Display-only leg fraction; Progress01 is never the save authority for a patrol.
        public float LegProgress01(JobId jobId)
        {
            if (!_jobs.TryGetValue(jobId.Value, out var state) ||
                state.Route == null ||
                state.Route.WaypointCount == 0)
            {
                return 0f;
            }

            var dwell = state.Route.WaypointAt(state.Cursor).DwellMinutes;
            if (dwell <= 0f)
            {
                return 1f;
            }

            var fraction = state.LegWork / dwell;
            return fraction < 0f ? 0f : fraction > 1f ? 1f : fraction;
        }

        public bool TryGetCursor(JobId jobId, out int cursor, out int direction)
        {
            cursor = 0;
            direction = 1;
            if (!_jobs.TryGetValue(jobId.Value, out var state))
            {
                return false;
            }

            cursor = state.Cursor;
            direction = state.Direction;
            return true;
        }

        public void RestoreCursor(JobId jobId, int cursor, int direction)
        {
            if (!_jobs.TryGetValue(jobId.Value, out var state) || state.Route == null)
            {
                return;
            }

            state.Cursor = ClampCursor(cursor, state.Route.WaypointCount);
            state.Direction = direction < 0 ? -1 : 1;
            state.LegWork = 0f;
        }

        // ------------------------------------------------------------------ state

        private PatrolJobState StateFor(in JobView job)
        {
            if (_jobs.TryGetValue(job.Id.Value, out var state) && state.Route != null)
            {
                return state;
            }

            state = new PatrolJobState
            {
                JobId = job.Id.Value,
                Route = PatrolRoute.Single(job.Id.Value, job.Position)
            };
            _jobs[job.Id.Value] = state;
            return state;
        }

        private PatrolWorker WorkerFor(long workerId, in JobView job)
        {
            if (_workers.TryGetValue(workerId, out var patrolWorker) && patrolWorker.JobId == job.Id.Value)
            {
                return patrolWorker;
            }

            patrolWorker = new PatrolWorker { JobId = job.Id.Value };
            _workers[workerId] = patrolWorker;
            return patrolWorker;
        }

        private static void AttachAtNearest(PatrolWorker patrolWorker, PatrolJobState state, JobVec2 position)
        {
            state.Cursor = NearestWaypoint(state.Route, position);
            state.Direction = 1;
            state.LegWork = 0f;
            patrolWorker.Attached = true;
        }

        private static int NearestWaypoint(PatrolRoute route, JobVec2 from)
        {
            var best = 0;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < route.WaypointCount; i++)
            {
                var distance = route.WaypointAt(i).Point.DistanceSq(from);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
        }

        private static int NextCursor(PatrolJobState state)
        {
            var count = state.Route.WaypointCount;
            if (count <= 1)
            {
                return 0;
            }

            if (state.Route.Closed)
            {
                var next = state.Cursor + 1;
                return next >= count ? 0 : next;
            }

            if (state.Cursor >= count - 1)
            {
                state.Direction = -1;
            }
            else if (state.Cursor <= 0)
            {
                state.Direction = 1;
            }

            var cursor = state.Cursor + state.Direction;
            if (cursor < 0)
            {
                return 1;
            }

            return cursor >= count ? count - 2 : cursor;
        }

        private static int ClampCursor(int cursor, int count)
        {
            if (count <= 0)
            {
                return 0;
            }

            if (cursor < 0)
            {
                return 0;
            }

            return cursor >= count ? count - 1 : cursor;
        }

        private void RemoveWorkersOf(long jobId)
        {
            var remove = new List<long>(2);
            foreach (var pair in _workers)
            {
                if (pair.Value.JobId == jobId)
                {
                    remove.Add(pair.Key);
                }
            }

            for (var i = 0; i < remove.Count; i++)
            {
                _workers.Remove(remove[i]);
            }
        }

        private sealed class PatrolJobState
        {
            public long JobId;
            public PatrolRoute Route;
            public int Cursor;
            public int Direction = 1;
            public float LegWork;
        }

        private sealed class PatrolWorker
        {
            public long JobId;
            public bool Attached;
        }
    }
}
