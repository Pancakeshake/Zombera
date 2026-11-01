// JobBoard standing-post API: registry ownership, post/route add-remove, save capture and the restore
// reconciliation that re-attaches a restored job to its post or re-posts a post whose job is gone.
using System;
using System.Collections.Generic;
using Zombera.Jobs.Handlers;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        private StandingPostRegistry _posts;

        public StandingPostRegistry Posts => _posts ??= new StandingPostRegistry(this);

        public JobId AddGuardPost(GuardPost post)
        {
            if (!Posts.AddPost(post))
            {
                return JobId.None;
            }

            return Posts.TryGetPostJob(post.Id, out var jobId) ? jobId : JobId.None;
        }

        public bool RemoveGuardPost(long postId) => Posts.RemovePost(postId);

        public JobId AddPatrolRoute(PatrolRoute route)
        {
            if (!Posts.AddRoute(route))
            {
                return JobId.None;
            }

            return Posts.TryGetRouteJob(route.Id, out var jobId) ? jobId : JobId.None;
        }

        public bool RemovePatrolRoute(long routeId) => Posts.RemoveRoute(routeId);

        private void CapturePosts(JobBoardSaveData data)
        {
            Posts.CaptureTo(data);
            CapturePatrolCursors(data);
        }

        private void CapturePatrolCursors(JobBoardSaveData data)
        {
            if (!TryGetHandler(JobColumns.Patrol, out var handler) || handler is not PatrolJobHandler patrol)
            {
                return;
            }

            for (var i = 0; i < Posts.RouteCount; i++)
            {
                var route = Posts.RouteAt(i);
                if (route == null ||
                    !Posts.TryGetRouteJob(route.Id, out var jobId) ||
                    !patrol.TryGetCursor(jobId, out var cursor, out var direction))
                {
                    continue;
                }

                data.patrolCursors.Add(new PatrolCursorSaveEntry
                {
                    jobId = jobId.Value,
                    cursor = cursor,
                    direction = direction
                });
            }
        }

        private void RestorePosts(JobBoardSaveData data)
        {
            Posts.Clear();
            Posts.RestoreFromSave(data.guardPosts, data.patrolRoutes);
            ReconcileGuardPosts();
            ReconcilePatrolRoutes();
            RestorePatrolCursors(data);
        }

        private void ReconcileGuardPosts()
        {
            for (var i = 0; i < Posts.PostCount; i++)
            {
                var post = Posts.PostAt(i);
                if (TryKeepMappedJob(post.Id, JobColumns.Guard, post.Point, out var jobId))
                {
                    continue;
                }

                if (TryFindStandingJob(JobColumns.Guard, post.Point, out jobId))
                {
                    Posts.SetPostJob(post.Id, jobId);
                    BindRestoredHandler(jobId, JobColumns.Guard);
                    continue;
                }

                Posts.RepostPost(post.Id);
            }
        }

        private void ReconcilePatrolRoutes()
        {
            for (var i = 0; i < Posts.RouteCount; i++)
            {
                var route = Posts.RouteAt(i);
                if (route == null || route.WaypointCount == 0)
                {
                    continue;
                }

                var first = route.WaypointAt(0).Point;
                if (TryKeepMappedJob(route.Id, JobColumns.Patrol, first, out var jobId))
                {
                    continue;
                }

                if (TryFindStandingJob(JobColumns.Patrol, first, out jobId))
                {
                    Posts.SetRouteJob(route.Id, jobId);
                    BindRestoredHandler(jobId, JobColumns.Patrol);
                    continue;
                }

                Posts.RepostRoute(route.Id);
            }
        }

        private bool TryKeepMappedJob(long postId, string typeId, JobVec2 point, out JobId jobId)
        {
            jobId = JobId.None;
            if (!TryGetPostOrRouteJob(postId, typeId, out jobId))
            {
                return false;
            }

            if (!TryGetRecord(jobId, out var record) ||
                !string.Equals(record.Spec.TypeId, typeId, StringComparison.Ordinal) ||
                record.Spec.Position.DistanceSq(point) > 0.25f)
            {
                jobId = JobId.None;
                return false;
            }

            BindRestoredHandler(jobId, typeId);
            return true;
        }

        private bool TryGetPostOrRouteJob(long id, string typeId, out JobId jobId)
        {
            jobId = JobId.None;
            if (string.Equals(typeId, JobColumns.Guard, StringComparison.Ordinal))
            {
                return Posts.TryGetPostJob(id, out jobId) && !jobId.IsNone;
            }

            return Posts.TryGetRouteJob(id, out jobId) && !jobId.IsNone;
        }

        private bool TryFindStandingJob(string typeId, JobVec2 point, out JobId jobId)
        {
            jobId = JobId.None;
            for (var slot = 0; slot < _slots.Count; slot++)
            {
                var record = _slots[slot];
                if (record == null ||
                    !string.Equals(record.Spec.TypeId, typeId, StringComparison.Ordinal) ||
                    record.Spec.Position.DistanceSq(point) > 0.25f ||
                    Posts.IsJobMapped(record.Id))
                {
                    continue;
                }

                jobId = record.Id;
                return true;
            }

            return false;
        }

        private void BindRestoredHandler(JobId jobId, string typeId)
        {
            if (string.Equals(typeId, JobColumns.Guard, StringComparison.Ordinal))
            {
                if (TryGetHandler(JobColumns.Guard, out var guardHandler) &&
                    guardHandler is GuardJobHandler guard &&
                    Posts.TryGetPostJobOfJob(jobId, out var post))
                {
                    guard.Attach(jobId, post);
                }

                return;
            }

            if (TryGetHandler(JobColumns.Patrol, out var patrolHandler) &&
                patrolHandler is PatrolJobHandler patrol &&
                Posts.TryGetRouteJobOfJob(jobId, out var route))
            {
                patrol.Attach(jobId, route);
            }
        }

        private void RestorePatrolCursors(JobBoardSaveData data)
        {
            if (data.patrolCursors == null ||
                !TryGetHandler(JobColumns.Patrol, out var handler) ||
                handler is not PatrolJobHandler patrol)
            {
                return;
            }

            for (var i = 0; i < data.patrolCursors.Count; i++)
            {
                var entry = data.patrolCursors[i];
                if (entry != null && entry.jobId > 0L)
                {
                    patrol.RestoreCursor(new JobId(entry.jobId), entry.cursor, entry.direction);
                }
            }
        }
    }
}
