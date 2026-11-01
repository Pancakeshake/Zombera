// One post per (StructureId, typeId) while a job is pending (PLAN §6.1). The poster also resets the
// record's live-job fields when a job is posted, so `progress`/`consumed` on the record always belong
// to the job that is running now and a save round trip restores exactly that job.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.Building
{
    /// <summary>One construction job the board already holds, as read back for a poster rebuild.</summary>
    public readonly struct PostedConstructionJob
    {
        public PostedConstructionJob(long structureId, ConstructionJobType jobType, JobId jobId)
        {
            StructureId = structureId;
            JobType = jobType;
            JobId = jobId;
        }

        public long StructureId { get; }

        public ConstructionJobType JobType { get; }

        public JobId JobId { get; }
    }

    /// <summary>
    /// Dedupes construction job posts and prepares the owner record. A caller that loses the race
    /// gets <c>false</c> and the already-open <see cref="JobId"/>; nothing is posted twice.
    /// </summary>
    public sealed class ConstructionJobPoster
    {
        /// <summary>JobBoard.Post has an <c>in</c> parameter, so the callback carries it too.</summary>
        public delegate JobId PostCallback(in JobSpec spec);

        /// <summary>Upper bound so a leak can never grow the table without limit.</summary>
        public const int MaxPending = 128;

        private readonly Dictionary<PendingKey, JobId> _pending = new();

        public int PendingCount => _pending.Count;

        /// <summary>
        /// Replaces the pending table with the board's live jobs. The board saves and restores its
        /// jobs while this table is memory only, so the host rebuilds after a load before posting
        /// again (PLAN §6.1). Returns the number of construction jobs adopted.
        /// </summary>
        public int Rebuild(IReadOnlyList<PostedConstructionJob> jobs)
        {
            _pending.Clear();
            if (jobs == null)
            {
                return 0;
            }

            for (var i = 0; i < jobs.Count; i++)
            {
                var job = jobs[i];
                if (job.JobId.IsNone)
                {
                    continue;
                }

                _pending[new PendingKey(job.StructureId, job.JobType)] = job.JobId;
            }

            return _pending.Count;
        }

        public bool IsPending(long structureId, ConstructionJobType jobType) =>
            _pending.ContainsKey(new PendingKey(structureId, jobType));

        public bool TryGetJobId(long structureId, ConstructionJobType jobType, out JobId jobId) =>
            _pending.TryGetValue(new PendingKey(structureId, jobType), out jobId);

        /// <summary>
        /// Posts <paramref name="spec"/> unless this (structure, type) already has an open job.
        /// On success the record's progress/consumed/reserved fields are reset for the new job.
        /// </summary>
        public bool TryPost(
            StructureRecord record,
            ConstructionJobType jobType,
            in JobSpec spec,
            PostCallback post,
            out JobId jobId) =>
            TryPostCore(record, jobType, in spec, post, true, out jobId);

        /// <summary>
        /// Posts the missing job for a site that is already under construction (a saved/spawned Site
        /// with no job on the board). Dedupe is identical to <see cref="TryPost"/>, but the record's
        /// progress and consumed flag are left exactly as saved: a reload must not reset the work, and
        /// a consumed site must not be charged a second time.
        /// </summary>
        public bool TryPostResumed(
            StructureRecord record,
            ConstructionJobType jobType,
            in JobSpec spec,
            PostCallback post,
            out JobId jobId) =>
            TryPostCore(record, jobType, in spec, post, false, out jobId);

        private bool TryPostCore(
            StructureRecord record,
            ConstructionJobType jobType,
            in JobSpec spec,
            PostCallback post,
            bool prepareRecord,
            out JobId jobId)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            if (post == null)
            {
                throw new ArgumentNullException(nameof(post));
            }

            var key = new PendingKey(record.StructureId.Value, jobType);
            if (_pending.TryGetValue(key, out jobId))
            {
                return false;
            }

            if (_pending.Count >= MaxPending)
            {
                jobId = JobId.None;
                return false;
            }

            jobId = post(in spec);
            if (jobId.IsNone)
            {
                return false;
            }

            _pending[key] = jobId;
            if (prepareRecord)
            {
                PrepareRecord(jobType, record, ConstructionJobSpec.DecodeCost(spec.RequiredItems));
            }

            return true;
        }

        /// <summary>Clears the pending entry for a finished or cancelled job.</summary>
        public bool Release(long structureId, ConstructionJobType jobType) =>
            _pending.Remove(new PendingKey(structureId, jobType));

        /// <summary>Clears the entry only when it still names <paramref name="expected"/>.</summary>
        public bool Release(long structureId, ConstructionJobType jobType, JobId expected)
        {
            var key = new PendingKey(structureId, jobType);
            if (!_pending.TryGetValue(key, out var current) || current != expected)
            {
                return false;
            }

            _pending.Remove(key);
            return true;
        }

        public void Clear() => _pending.Clear();

        /// <summary>
        /// A new job starts with no progress and no materials taken; a build also returns the piece to
        /// Site. Upgrade/repair/deconstruct leave the piece's own state (Complete/Broken) alone.
        /// </summary>
        public static void PrepareRecord(ConstructionJobType jobType, StructureRecord record, ItemCost[] reserved)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            record.Progress = 0f;
            record.Consumed = false;
            record.ReservedMaterials = reserved ?? Array.Empty<ItemCost>();
            if (jobType == ConstructionJobType.Build)
            {
                record.State = StructureState.Site;
            }
        }

        private readonly struct PendingKey : IEquatable<PendingKey>
        {
            private readonly long _structureId;
            private readonly ConstructionJobType _jobType;

            internal PendingKey(long structureId, ConstructionJobType jobType)
            {
                _structureId = structureId;
                _jobType = jobType;
            }

            public bool Equals(PendingKey other) => _structureId == other._structureId && _jobType == other._jobType;

            public override bool Equals(object obj) => obj is PendingKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (_structureId.GetHashCode() * 397) ^ (int)_jobType;
                }
            }
        }
    }
}
