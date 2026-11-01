// Guard handler: a standing post that never completes. The first guard holds the post point, a second
// guard on a 2-worker post holds the opposite side of the radius, and an investigate order retargets
// the guard to a clamped point until it expires and the guard returns to the post.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs.Handlers
{
    public sealed class GuardJobHandler : IJobWorkHandler
    {
        private readonly Dictionary<long, GuardPost> _posts = new();
        private readonly Dictionary<long, GuardClaim> _claims = new();

        // Absolute game hour the host last reported; investigate deadlines are measured against it.
        public float GameHourNow { get; set; }

        public void Attach(JobId jobId, GuardPost post)
        {
            if (jobId.IsNone)
            {
                return;
            }

            _posts[jobId.Value] = post;
        }

        public void Detach(JobId jobId)
        {
            if (jobId.IsNone)
            {
                return;
            }

            _posts.Remove(jobId.Value);
            RemoveClaimsOf(jobId.Value);
        }

        public bool TryGetPost(JobId jobId, out GuardPost post)
        {
            post = default;
            return !jobId.IsNone && _posts.TryGetValue(jobId.Value, out post);
        }

        public bool CanStart(in IJobWorker worker, in JobView job) => !job.Id.IsNone;

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            var claim = ClaimFor(worker, in job);
            if (!claim.HasInvestigate)
            {
                return WorkResult.Continue;
            }

            if (claim.PendingRetarget)
            {
                claim.PendingRetarget = false;
                return WorkResult.Retarget;
            }

            claim.RemainingHours -= dtWork / 60f;
            if (claim.RemainingHours > 0f)
            {
                return WorkResult.Continue;
            }

            claim.HasInvestigate = false;
            claim.PendingRetarget = false;
            return WorkResult.Retarget;
        }

        // Called by the host's reaction seam: clamp the point to this guard's post and retarget next tick.
        public bool SetInvestigatePoint(long workerId, float x, float z, float expiresAtGameHour)
        {
            if (!_claims.TryGetValue(workerId, out var claim))
            {
                return false;
            }

            claim.Investigate = ClampToRadius(claim.Post, new JobVec2(x, z));
            claim.HasInvestigate = true;
            claim.PendingRetarget = true;
            var remaining = expiresAtGameHour - GameHourNow;
            claim.RemainingHours = remaining > 0f ? remaining : 0.01f;
            return true;
        }

        public bool TryGetFacing(long workerId, out float yawDegrees)
        {
            yawDegrees = 0f;
            if (!_claims.TryGetValue(workerId, out var claim))
            {
                return false;
            }

            if (claim.HasInvestigate)
            {
                yawDegrees = YawBetween(claim.Post.Point, claim.Investigate);
                return true;
            }

            yawDegrees = claim.Side % 2 == 0
                ? claim.Post.Facing
                : GuardPost.NormalizeFacing(claim.Post.Facing + 180f);
            return true;
        }

        public bool TryGetInvestigatePoint(long workerId, out JobVec2 point)
        {
            point = default;
            if (!_claims.TryGetValue(workerId, out var claim) || !claim.HasInvestigate)
            {
                return false;
            }

            point = claim.Investigate;
            return true;
        }

        public bool TryGetWorkPoint(
            in IJobWorker worker,
            in JobView job,
            out JobVec2 point,
            out float radius)
        {
            var claim = ClaimFor(worker, in job);
            radius = claim.Post.Radius;
            if (claim.HasInvestigate)
            {
                point = claim.Investigate;
                return true;
            }

            point = claim.Side % 2 == 0
                ? claim.Post.Point
                : OppositeSide(claim.Post);
            return true;
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            // The post stays; only this worker's hold on it (and its side) is released.
            _claims.Remove(worker.WorkerId);
        }

        public void OnCompleted(in JobView job) => RemoveClaimsOf(job.Id.Value);

        // ------------------------------------------------------------------ claims

        private GuardClaim ClaimFor(in IJobWorker worker, in JobView job)
        {
            if (_claims.TryGetValue(worker.WorkerId, out var claim) && claim.JobId == job.Id.Value)
            {
                return claim;
            }

            claim = new GuardClaim
            {
                JobId = job.Id.Value,
                Post = ResolvePost(in job),
                Side = NextSide(job.Id.Value)
            };
            _claims[worker.WorkerId] = claim;
            return claim;
        }

        private GuardPost ResolvePost(in JobView job)
        {
            if (_posts.TryGetValue(job.Id.Value, out var post))
            {
                return post;
            }

            return new GuardPost(job.Id.Value, job.Position, job.Radius, 0f, 1);
        }

        private int NextSide(long jobId)
        {
            var side = 0;
            foreach (var pair in _claims)
            {
                if (pair.Value.JobId == jobId && pair.Value.Side == side)
                {
                    side++;
                }
            }

            return side;
        }

        private void RemoveClaimsOf(long jobId)
        {
            var remove = new List<long>(2);
            foreach (var pair in _claims)
            {
                if (pair.Value.JobId == jobId)
                {
                    remove.Add(pair.Key);
                }
            }

            for (var i = 0; i < remove.Count; i++)
            {
                _claims.Remove(remove[i]);
            }
        }

        private float CurrentHour => GameHourNow;
        private static JobVec2 ClampToRadius(GuardPost post, JobVec2 point)
        {
            var dx = point.X - post.Point.X;
            var dz = point.Z - post.Point.Z;
            var distanceSq = (dx * dx) + (dz * dz);
            var radiusSq = post.Radius * post.Radius;
            if (distanceSq <= radiusSq || distanceSq <= 1e-6f)
            {
                return point;
            }

            var scale = post.Radius / (float)Math.Sqrt(distanceSq);
            return new JobVec2(post.Point.X + (dx * scale), post.Point.Z + (dz * scale));
        }

        private static JobVec2 OppositeSide(GuardPost post)
        {
            var radians = post.Facing * (Math.PI / 180.0);
            var forwardX = (float)Math.Sin(radians);
            var forwardZ = (float)Math.Cos(radians);
            return new JobVec2(
                post.Point.X - (forwardX * post.Radius),
                post.Point.Z - (forwardZ * post.Radius));
        }

        private static float YawBetween(JobVec2 from, JobVec2 to)
        {
            var dx = to.X - from.X;
            var dz = to.Z - from.Z;
            if (Math.Abs(dx) < 1e-4f && Math.Abs(dz) < 1e-4f)
            {
                return 0f;
            }

            return GuardPost.NormalizeFacing((float)(Math.Atan2(dx, dz) * (180.0 / Math.PI)));
        }

        private sealed class GuardClaim
        {
            public long JobId;
            public GuardPost Post;
            public int Side;
            public bool HasInvestigate;
            public bool PendingRetarget;
            public JobVec2 Investigate;
            public float RemainingHours;
        }
    }
}
