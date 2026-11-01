// Board-owned registry of guard posts and patrol routes: adding one posts its standing job, removing
// one cancels it, and listing is index-based so UI reads allocate nothing per tick.
using System;
using System.Collections.Generic;
using Zombera.Jobs.Handlers;

namespace Zombera.Jobs
{
    public sealed class StandingPostRegistry
    {
        private readonly JobBoard _board;
        private readonly List<GuardPost> _posts = new();
        private readonly List<PatrolRoute> _routes = new();
        private readonly Dictionary<long, JobId> _postJobs = new();
        private readonly Dictionary<long, JobId> _routeJobs = new();

        internal StandingPostRegistry(JobBoard board)
        {
            _board = board ?? throw new ArgumentNullException(nameof(board));
        }

        public event Action Changed;

        public int PostCount => _posts.Count;

        public int RouteCount => _routes.Count;

        public GuardPost PostAt(int index) =>
            (uint)index < (uint)_posts.Count ? _posts[index] : default;

        public PatrolRoute RouteAt(int index) =>
            (uint)index < (uint)_routes.Count ? _routes[index] : null;

        public bool AddPost(GuardPost post)
        {
            if (FindPostIndex(post.Id) >= 0)
            {
                return false;
            }

            _posts.Add(post);
            _postJobs[post.Id] = PostGuard(post);
            Changed?.Invoke();
            return true;
        }

        public bool RemovePost(long postId)
        {
            var index = FindPostIndex(postId);
            if (index < 0)
            {
                return false;
            }

            CancelMapped(_postJobs, postId, guard: true);
            _posts.RemoveAt(index);
            _postJobs.Remove(postId);
            Changed?.Invoke();
            return true;
        }

        public bool AddRoute(PatrolRoute route)
        {
            if (route == null || FindRouteIndex(route.Id) >= 0)
            {
                return false;
            }

            _routes.Add(route);
            _routeJobs[route.Id] = PostRoute(route);
            Changed?.Invoke();
            return true;
        }

        public bool RemoveRoute(long routeId)
        {
            var index = FindRouteIndex(routeId);
            if (index < 0)
            {
                return false;
            }

            CancelMapped(_routeJobs, routeId, guard: false);
            _routes.RemoveAt(index);
            _routeJobs.Remove(routeId);
            Changed?.Invoke();
            return true;
        }

        public bool TryGetPostJob(long postId, out JobId jobId) => _postJobs.TryGetValue(postId, out jobId);

        public bool TryGetRouteJob(long routeId, out JobId jobId) => _routeJobs.TryGetValue(routeId, out jobId);

        public void CopyPosts(List<GuardPost> into)
        {
            if (into == null)
            {
                return;
            }

            into.Clear();
            for (var i = 0; i < _posts.Count; i++)
            {
                into.Add(_posts[i]);
            }
        }

        public void CopyRoutes(List<PatrolRoute> into)
        {
            if (into == null)
            {
                return;
            }

            into.Clear();
            for (var i = 0; i < _routes.Count; i++)
            {
                into.Add(_routes[i]);
            }
        }

        internal bool TryGetPostJobOfJob(JobId jobId, out GuardPost post)
        {
            post = default;
            for (var i = 0; i < _posts.Count; i++)
            {
                if (_postJobs.TryGetValue(_posts[i].Id, out var mapped) && mapped == jobId)
                {
                    post = _posts[i];
                    return true;
                }
            }

            return false;
        }

        internal bool TryGetRouteJobOfJob(JobId jobId, out PatrolRoute route)
        {
            route = null;
            for (var i = 0; i < _routes.Count; i++)
            {
                if (_routeJobs.TryGetValue(_routes[i].Id, out var mapped) && mapped == jobId)
                {
                    route = _routes[i];
                    return true;
                }
            }

            return false;
        }

        internal bool IsJobMapped(JobId jobId)
        {
            foreach (var pair in _postJobs)
            {
                if (pair.Value == jobId)
                {
                    return true;
                }
            }

            foreach (var pair in _routeJobs)
            {
                if (pair.Value == jobId)
                {
                    return true;
                }
            }

            return false;
        }

        internal void SetPostJob(long postId, JobId jobId) => _postJobs[postId] = jobId;

        internal void SetRouteJob(long routeId, JobId jobId) => _routeJobs[routeId] = jobId;

        // A restored post with no matching saved job posts a fresh standing job for the same data.
        internal JobId RepostPost(long postId)
        {
            var index = FindPostIndex(postId);
            if (index < 0)
            {
                return JobId.None;
            }

            var jobId = PostGuard(_posts[index]);
            _postJobs[postId] = jobId;
            return jobId;
        }

        internal JobId RepostRoute(long routeId)
        {
            var index = FindRouteIndex(routeId);
            if (index < 0)
            {
                return JobId.None;
            }

            var jobId = PostRoute(_routes[index]);
            _routeJobs[routeId] = jobId;
            return jobId;
        }

        // Re-attach every restored registry entry to the handler the board now has.
        internal void BindHandlers()
        {
            for (var i = 0; i < _posts.Count; i++)
            {
                if (_postJobs.TryGetValue(_posts[i].Id, out var jobId))
                {
                    BindGuard(jobId, _posts[i]);
                }
            }

            for (var i = 0; i < _routes.Count; i++)
            {
                if (_routeJobs.TryGetValue(_routes[i].Id, out var jobId))
                {
                    BindPatrol(jobId, _routes[i]);
                }
            }
        }

        internal void Clear()
        {
            _posts.Clear();
            _routes.Clear();
            _postJobs.Clear();
            _routeJobs.Clear();
        }

        internal void CaptureTo(JobBoardSaveData data)
        {
            if (data == null)
            {
                return;
            }

            for (var i = 0; i < _posts.Count; i++)
            {
                var post = _posts[i];
                _postJobs.TryGetValue(post.Id, out var jobId);
                data.guardPosts.Add(new GuardPostSaveEntry
                {
                    id = post.Id,
                    jobId = jobId.Value,
                    x = post.Point.X,
                    z = post.Point.Z,
                    radius = post.Radius,
                    facing = post.Facing,
                    maxWorkers = post.MaxWorkers
                });
            }

            for (var i = 0; i < _routes.Count; i++)
            {
                var route = _routes[i];
                _routeJobs.TryGetValue(route.Id, out var jobId);
                data.patrolRoutes.Add(ToSaveEntry(route, jobId));
            }
        }

        internal void RestoreFromSave(
            List<GuardPostSaveEntry> posts,
            List<PatrolRouteSaveEntry> routes)
        {
            RestorePosts(posts);
            RestoreRoutes(routes);
        }

        private void RestorePosts(List<GuardPostSaveEntry> posts)
        {
            if (posts == null)
            {
                return;
            }

            for (var i = 0; i < posts.Count; i++)
            {
                var entry = posts[i];
                if (entry == null ||
                    !GuardPost.TryCreate(
                        entry.id, entry.x, entry.z, entry.radius, entry.facing, entry.maxWorkers, out var post))
                {
                    continue;
                }

                _posts.Add(post);
                _postJobs[post.Id] = new JobId(entry.jobId);
            }
        }

        private void RestoreRoutes(List<PatrolRouteSaveEntry> routes)
        {
            if (routes == null)
            {
                return;
            }

            for (var i = 0; i < routes.Count; i++)
            {
                var entry = routes[i];
                if (entry == null || !TryBuildRoute(entry, out var route))
                {
                    continue;
                }

                _routes.Add(route);
                _routeJobs[route.Id] = new JobId(entry.jobId);
            }
        }

        private static bool TryBuildRoute(PatrolRouteSaveEntry entry, out PatrolRoute route)
        {
            route = null;
            var xs = entry.xs;
            var zs = entry.zs;
            if (xs == null || zs == null || xs.Length != zs.Length || xs.Length == 0 ||
                xs.Length > PatrolRoute.MaxWaypoints)
            {
                return false;
            }

            var points = new PatrolWaypoint[xs.Length];
            for (var i = 0; i < points.Length; i++)
            {
                var dwell = entry.dwell != null && i < entry.dwell.Length
                    ? entry.dwell[i]
                    : PatrolWaypoint.MinDwellMinutes;
                points[i] = new PatrolWaypoint(xs[i], zs[i], dwell);
            }

            return PatrolRoute.TryCreate(entry.id, points, entry.closed, entry.maxWorkers, out route);
        }

        private static PatrolRouteSaveEntry ToSaveEntry(PatrolRoute route, JobId jobId)
        {
            var xs = new float[route.WaypointCount];
            var zs = new float[route.WaypointCount];
            var dwell = new float[route.WaypointCount];
            for (var i = 0; i < route.WaypointCount; i++)
            {
                var waypoint = route.WaypointAt(i);
                xs[i] = waypoint.Point.X;
                zs[i] = waypoint.Point.Z;
                dwell[i] = waypoint.DwellMinutes;
            }

            return new PatrolRouteSaveEntry
            {
                id = route.Id,
                jobId = jobId.Value,
                closed = route.Closed,
                maxWorkers = route.MaxWorkers,
                xs = xs,
                zs = zs,
                dwell = dwell
            };
        }

        private JobId PostGuard(GuardPost post)
        {
            var spec = new JobSpec
            {
                TypeId = JobColumns.Guard,
                ColumnId = JobColumns.Guard,
                Position = post.Point,
                Radius = post.Radius,
                WorkAmount = 0f,
                SkillKey = JobColumns.SkillKeyAt(JobColumns.GuardIndex),
                OwnerKind = (byte)OwnerKind.Board,
                MaxWorkers = post.MaxWorkers,
                Noise = NoiseClass.Quiet,
                Outdoor = true,
                Repeat = true
            };

            var jobId = _board.Post(in spec);
            BindGuard(jobId, post);
            return jobId;
        }

        private JobId PostRoute(PatrolRoute route)
        {
            var first = route.WaypointAt(0).Point;
            var spec = new JobSpec
            {
                TypeId = JobColumns.Patrol,
                ColumnId = JobColumns.Patrol,
                Position = first,
                Radius = PatrolRoute.ArrivalRadius,
                WorkAmount = 0f,
                SkillKey = JobColumns.SkillKeyAt(JobColumns.PatrolIndex),
                OwnerKind = (byte)OwnerKind.Board,
                MaxWorkers = route.MaxWorkers,
                Noise = NoiseClass.Quiet,
                Outdoor = true,
                Repeat = true
            };

            var jobId = _board.Post(in spec);
            BindPatrol(jobId, route);
            return jobId;
        }

        private void BindGuard(JobId jobId, GuardPost post)
        {
            if (jobId.IsNone)
            {
                return;
            }

            if (_board.TryGetHandler(JobColumns.Guard, out var handler) && handler is GuardJobHandler guard)
            {
                guard.Attach(jobId, post);
            }
        }

        private void BindPatrol(JobId jobId, PatrolRoute route)
        {
            if (jobId.IsNone)
            {
                return;
            }

            if (_board.TryGetHandler(JobColumns.Patrol, out var handler) && handler is PatrolJobHandler patrol)
            {
                patrol.Attach(jobId, route);
            }
        }

        private void CancelMapped(Dictionary<long, JobId> map, long id, bool guard)
        {
            if (!map.TryGetValue(id, out var jobId))
            {
                return;
            }

            _board.Cancel(jobId, "post removed");
            if (guard)
            {
                if (_board.TryGetHandler(JobColumns.Guard, out var handler) && handler is GuardJobHandler guardHandler)
                {
                    guardHandler.Detach(jobId);
                }
            }
            else if (_board.TryGetHandler(JobColumns.Patrol, out var handler) &&
                     handler is PatrolJobHandler patrolHandler)
            {
                patrolHandler.Detach(jobId);
            }
        }

        private int FindPostIndex(long postId)
        {
            for (var i = 0; i < _posts.Count; i++)
            {
                if (_posts[i].Id == postId)
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindRouteIndex(long routeId)
        {
            for (var i = 0; i < _routes.Count; i++)
            {
                if (_routes[i].Id == routeId)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
