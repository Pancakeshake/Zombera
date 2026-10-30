// TEMPORARY legacy bridge for Crafting only. The poll-based provider keeps emitting WorkTaskDescriptors;
// this poster turns new ones into board jobs, cancels vanished ones, and registers the handler that
// reuses the old execution arm. Crafting will post directly, at which point this file, the provider
// poll and the handler below retire.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Inventory.Crafting;
using Zombera.Jobs;

// Zombera.Inventory and Zombera.Jobs both declare OwnerKind; our files always use the jobs one.
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.Characters.Work
{
    public sealed class LegacyProviderPoster
    {
        private const float DefaultWorkMinutes = 30f;
        private const float CraftWorkMinutes = 20f;
        private const float DefaultRadius = 1.5f;

        private readonly JobBoard _board;
        private readonly List<IWorkTaskProvider> _providers;
        private readonly float _refreshSeconds;
        private readonly List<WorkTaskDescriptor> _buffer = new();
        private readonly Dictionary<LegacyKey, JobId> _posted = new();
        private readonly Dictionary<long, WorkTaskDescriptor> _descriptorByJob = new();
        private readonly HashSet<LegacyKey> _seen = new();
        private readonly List<LegacyKey> _vanished = new();
        private readonly List<LegacyKey> _stale = new();
        private readonly Dictionary<string, IJobWorkHandler> _legacyHandlers = new(StringComparer.Ordinal);
        private readonly LegacyTypeRetirement _retirement;

        private float _refreshedAt = float.NegativeInfinity;

        public LegacyProviderPoster(JobBoard board, List<IWorkTaskProvider> providers, float refreshSeconds)
        {
            _board = board;
            _providers = providers;
            _refreshSeconds = Mathf.Max(0.05f, refreshSeconds);
            _retirement = new LegacyTypeRetirement(TypeIdsOf(LegacyJobTypeMap.All));
        }

        // Completed collection passes; the host waits for one after a load before cancelling restored owners.
        public int Passes { get; private set; }

        public void RegisterHandlers()
        {
            RegisterLegacyHandler(WorkJobType.Crafting, new LegacyCraftHandler(this));
        }

        private void RegisterLegacyHandler(WorkJobType jobType, IJobWorkHandler handler)
        {
            var typeId = LegacyJobTypeMap.TypeIdOf(jobType);
            if (string.IsNullOrEmpty(typeId))
            {
                return;
            }

            _legacyHandlers[typeId] = handler;
            _board.RegisterHandler(typeId, handler);
        }

        public bool IsRetired(string typeId) => _retirement.IsRetired(typeId);

        // Stops posting the type and cancels the jobs this poster already posted for it. Returns how
        // many jobs were cancelled; a second call is a no-op. Called when an owner handler takes over.
        public int RetireType(string typeId)
        {
            if (!_retirement.SetRetired(typeId, true))
            {
                return 0;
            }

            _stale.Clear();
            foreach (var pair in _posted)
            {
                if (string.Equals(LegacyJobTypeMap.TypeIdOf(pair.Key.JobType), typeId, StringComparison.Ordinal))
                {
                    _stale.Add(pair.Key);
                }
            }

            var cancelled = 0;
            for (var i = 0; i < _stale.Count; i++)
            {
                var key = _stale[i];
                if (!_posted.TryGetValue(key, out var id))
                {
                    continue;
                }

                _descriptorByJob.Remove(id.Value);
                _posted.Remove(key);
                _board.Cancel(id, "legacy bridge retired for owner handler");
                cancelled++;
            }

            _stale.Clear();
            return cancelled;
        }

        // Hot reload / test path: re-enables posting and puts the legacy handler back on the board.
        public void RestoreType(string typeId)
        {
            if (!_retirement.SetRetired(typeId, false))
            {
                return;
            }

            if (_legacyHandlers.TryGetValue(typeId, out var handler))
            {
                _board.RegisterHandler(typeId, handler);
            }
        }

        private static string[] TypeIdsOf(WorkJobType[] jobTypes)
        {
            var typeIds = new string[jobTypes.Length];
            for (var i = 0; i < jobTypes.Length; i++)
            {
                typeIds[i] = LegacyJobTypeMap.TypeIdOf(jobTypes[i]);
            }

            return typeIds;
        }

        // A board restore replaces every job record, so the poster's own diff table must be dropped:
        // the next provider pass re-posts each legacy job and Post() re-binds it by owner key.
        public void ResetPostedState()
        {
            _posted.Clear();
            _descriptorByJob.Clear();
            _buffer.Clear();
            _seen.Clear();
            _vanished.Clear();
            _refreshedAt = float.NegativeInfinity;
        }

        // Polls the providers at the old shared-buffer cadence. No new job is posted unless the world walk
        // produced one that was not posted on the previous pass.
        public void PosterTick()
        {
            var now = Time.unscaledTime;
            if (now - _refreshedAt < _refreshSeconds)
            {
                return;
            }

            _refreshedAt = now;
            _buffer.Clear();
            for (var i = 0; i < _providers.Count; i++)
            {
                _providers[i].CollectAvailableTasks(_buffer);
            }

            Passes++;
            DiffAndPost();
        }

        internal bool TryGetDescriptor(JobId id, out WorkTaskDescriptor descriptor) =>
            _descriptorByJob.TryGetValue(id.Value, out descriptor);

        private void DiffAndPost()
        {
            ForgetFinishedJobs();
            _seen.Clear();
            for (var i = 0; i < _buffer.Count; i++)
            {
                var descriptor = _buffer[i];
                if (!descriptor.IsValid ||
                    _retirement.IsRetired(LegacyJobTypeMap.TypeIdOf(descriptor.jobType)))
                {
                    continue;
                }

                var key = new LegacyKey(descriptor.sourceInstanceId, descriptor.jobType);
                _seen.Add(key);
                if (_posted.ContainsKey(key))
                {
                    continue;
                }

                var id = _board.Post(BuildSpec(descriptor));
                _posted[key] = id;
                _descriptorByJob[id.Value] = descriptor;
            }

            CollectVanished();
            CancelVanished();
        }

        // A handler may complete a job while its source still exists (a full inventory, an early Done).
        // Forget the finished id so the next pass can post it again instead of hiding it forever.
        private void ForgetFinishedJobs()
        {
            _stale.Clear();
            foreach (var pair in _posted)
            {
                if (!_board.TryGetJob(pair.Value, out _))
                {
                    _stale.Add(pair.Key);
                }
            }

            for (var i = 0; i < _stale.Count; i++)
            {
                var key = _stale[i];
                if (_posted.TryGetValue(key, out var id))
                {
                    _descriptorByJob.Remove(id.Value);
                    _posted.Remove(key);
                }
            }

            _stale.Clear();
        }

        private void CollectVanished()
        {
            _vanished.Clear();
            foreach (var pair in _posted)
            {
                if (!_seen.Contains(pair.Key))
                {
                    _vanished.Add(pair.Key);
                }
            }
        }

        private void CancelVanished()
        {
            for (var i = 0; i < _vanished.Count; i++)
            {
                var key = _vanished[i];
                var id = _posted[key];
                _descriptorByJob.Remove(id.Value);
                _posted.Remove(key);
                _board.Cancel(id, "legacy source vanished");
            }

            _vanished.Clear();
        }

        private static JobSpec BuildSpec(WorkTaskDescriptor descriptor)
        {
            var jobType = descriptor.jobType;
            var position = descriptor.worldPosition;
            return new JobSpec
            {
                TypeId = LegacyJobTypeMap.TypeIdOf(jobType),
                ColumnId = LegacyJobTypeMap.ColumnIdOf(jobType),
                Position = new JobVec2(position.x, position.z),
                Radius = DefaultRadius,
                WorkAmount = WorkAmountOf(jobType),
                SkillKey = LegacyJobTypeMap.SkillKeyOf(jobType),
                OwnerKind = (byte)OwnerKindOf(jobType),
                OwnerId = descriptor.sourceInstanceId,
                MaxWorkers = 1,
                Noise = NoiseOf(jobType),
                Outdoor = IsOutdoor(jobType),
                Repeat = false
            };
        }

        private static float WorkAmountOf(WorkJobType jobType) =>
            jobType == WorkJobType.Crafting ? CraftWorkMinutes : DefaultWorkMinutes;

        private static JobOwnerKind OwnerKindOf(WorkJobType jobType) =>
            jobType == WorkJobType.Crafting ? JobOwnerKind.Bill : JobOwnerKind.Structure;

        private static NoiseClass NoiseOf(WorkJobType jobType) =>
            jobType == WorkJobType.Mining ? NoiseClass.Normal : NoiseClass.Quiet;

        private static bool IsOutdoor(WorkJobType jobType) => jobType is WorkJobType.Mining;

        private readonly struct LegacyKey : System.IEquatable<LegacyKey>
        {
            private readonly int _sourceInstanceId;
            private readonly WorkJobType _jobType;

            public LegacyKey(int sourceInstanceId, WorkJobType jobType)
            {
                _sourceInstanceId = sourceInstanceId;
                _jobType = jobType;
            }

            public WorkJobType JobType => _jobType;

            public bool Equals(LegacyKey other) =>
                _sourceInstanceId == other._sourceInstanceId && _jobType == other._jobType;

            public override bool Equals(object obj) => obj is LegacyKey other && Equals(other);

            public override int GetHashCode() => (_sourceInstanceId * 397) ^ (int)_jobType;
        }

        internal abstract class LegacyHandlerBase : IJobWorkHandler
        {
            protected readonly LegacyProviderPoster Poster;

            protected LegacyHandlerBase(LegacyProviderPoster poster)
            {
                Poster = poster;
            }

            public virtual bool CanStart(in IJobWorker worker, in JobView job) =>
                Poster != null && Poster.TryGetDescriptor(job.Id, out _);

            public abstract WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork);

            public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
            {
            }

            public void OnCompleted(in JobView job)
            {
            }

            // The board already carries the spec position/radius; the legacy arm has no extra work point.
            public bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius)
            {
                point = job.Position;
                radius = job.Radius;
                return true;
            }
        }

        // Craft: the station queue owns item progress; the board only keeps the claim while the entry lives.
        internal sealed class LegacyCraftHandler : LegacyHandlerBase
        {
            public LegacyCraftHandler(LegacyProviderPoster poster) : base(poster)
            {
            }

            public override bool CanStart(in IJobWorker worker, in JobView job)
            {
                if (!Poster.TryGetDescriptor(job.Id, out var task))
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(task.requiredUnitId) &&
                    !string.Equals(worker.SaveKey, task.requiredUnitId, System.StringComparison.Ordinal))
                {
                    return false;
                }

                var entry = CraftingWorkTaskProvider.ResolveEntry(task);
                return entry != null && !IsFinished(entry);
            }

            public override WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
            {
                _ = dtWork;
                if (!Poster.TryGetDescriptor(job.Id, out var task))
                {
                    return WorkResult.Done;
                }

                var entry = CraftingWorkTaskProvider.ResolveEntry(task);
                return entry == null || IsFinished(entry) ? WorkResult.Done : WorkResult.Continue;
            }

            private static bool IsFinished(CraftingQueueEntry entry) =>
                entry.status is CraftingStatus.Complete or CraftingStatus.Failed or CraftingStatus.Cancelled;
        }
    }
}
