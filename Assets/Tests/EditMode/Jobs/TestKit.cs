// Small builders shared by the jobs tests: specs, contexts, rosters, profiles and state reads.
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    internal static class JobsTestKit
    {
        // Long enough that a Continue handler never finishes a job during a test.
        public const float LongWork = 10000f;

        public static JobSpec Spec(string typeId, string columnId, float x = 0f, float z = 0f) =>
            new JobSpec
            {
                TypeId = typeId,
                ColumnId = columnId,
                Position = new JobVec2(x, z),
                Radius = 1f,
                WorkAmount = LongWork,
                SkillKey = JobColumns.SkillKeyOf(columnId),
                MaxWorkers = 1,
                Noise = NoiseClass.Quiet,
                OwnerKind = (byte)OwnerKind.None
            };

        public static JobSpec Owned(
            string typeId,
            string columnId,
            OwnerKind kind,
            long ownerId,
            float x = 0f,
            float z = 0f)
        {
            var spec = Spec(typeId, columnId, x, z);
            spec.OwnerKind = (byte)kind;
            spec.OwnerId = ownerId;
            return spec;
        }

        public static JobPolicyContext Context(
            float hour = 12f,
            bool isNight = false,
            ThreatPosture posture = ThreatPosture.Calm,
            bool quietHours = false) =>
            new JobPolicyContext
            {
                Hour = hour,
                IsNight = isNight,
                Posture = posture,
                QuietHours = quietHours
            };

        public static List<IJobWorker> Roster(params IJobWorker[] workers) => new List<IJobWorker>(workers);

        public static MemberJobProfile Profile(JobBoard board, IJobWorker worker) =>
            board.Profiles.GetOrCreate(worker.WorkerId, worker.SaveKey);

        // Writes a cell as a player click and wakes the member, mirroring the UI path.
        public static MemberJobProfile PlayerPriority(
            JobBoard board,
            IJobWorker worker,
            int column,
            int value)
        {
            var profile = Profile(board, worker);
            profile.SetByPlayer(column, value);
            board.NotifyProfileChanged(worker.WorkerId);
            return profile;
        }

        public static void SetSchedule(JobBoard board, IJobWorker worker, ScheduleSlot slot)
        {
            var profile = Profile(board, worker);
            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                profile.Schedule[hour] = slot;
            }
        }

        public static JobState StateOf(JobBoard board, JobId id) =>
            board.TryGetJob(id, out var view) ? view.State : JobState.Done;

        public static float ProgressOf(JobBoard board, JobId id) =>
            board.TryGetJob(id, out var view) ? view.Progress01 : -1f;

        public static JobId ClaimedJobId(JobBoard board, IJobWorker worker) =>
            board.TryGetClaim(worker.WorkerId, out var claim) ? claim.Id : JobId.None;
    }
}
