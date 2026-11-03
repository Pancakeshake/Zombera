// Job board core: slot store, post/rebind, cancel/complete, handlers, events and posture wiring.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        private readonly List<JobRecord> _slots = new();
        private readonly Stack<int> _freeSlots = new();
        private readonly Dictionary<long, int> _slotById = new();
        private readonly Dictionary<long, long> _workerToJob = new();
        private readonly Dictionary<long, IJobWorker> _workerRefs = new();
        private readonly Dictionary<long, JobVec2> _lastPositions = new();
        private readonly HashSet<long> _dirtyWorkers = new();
        private readonly Dictionary<WorkerJobKey, int> _unreachableUntil = new();
        private readonly Dictionary<string, IJobWorkHandler> _handlers = new(StringComparer.Ordinal);
        private readonly JobSpatialIndex _spatial = new(JobColumns.Count);
        private readonly JobProfileBook _profiles = new();
        private readonly XpLedger _xp = new();
        private readonly ThreatPostureModel _posture = new();
        private readonly int[] _bestSlots = new int[PrefilterCount];
        private readonly float[] _bestDistances = new float[PrefilterCount];
        private readonly long[] _bestIds = new long[PrefilterCount];
        private long _nextJobId = 1L;
        private int _activeCount;
        private int _schedulerCursor;
        private int _schedulerTicks;
        private bool _allDirty;
        private bool _quietHours;

        // Last claim context the host supplied; used to re-check claim-time rules on Retarget.
        private JobPolicyContext _lastContext;

        private const int PrefilterCount = 4;

        public event Action<JobId, JobState> JobStateChanged;

        public event Action<long, JobId> ClaimChanged;

        public event Action<long, string, float> XpAwarded;

        public event Action<string> Log;

        public JobProfileBook Profiles => _profiles;

        public JobSpatialIndex SpatialIndex => _spatial;

        public IJobTravelCost TravelCost { get; set; }

        public IJobLightQuery LightQuery { get; set; }

        public ISkillCurve SkillCurve { get; set; } = DefaultSkillCurve.Instance;

        public ThreatPosture Posture => _posture.Posture;

        public float PostureLastRaiseHour => _posture.LastRaiseHour;

        public string PostureReason => _posture.Reason;

        public int ActiveJobCount => _activeCount;

        public int SchedulerCursor => _schedulerCursor;

        public bool QuietHours
        {
            get => _quietHours;
            set => _quietHours = value;
        }

        public float LabourXpPerGameHour
        {
            get => _xp.XpPerGameHour;
            set => _xp.XpPerGameHour = value;
        }

        public float LabourXpHalfAfterHours
        {
            get => _xp.DiminishAfterHours;
            set => _xp.DiminishAfterHours = value;
        }

        public float LabourXpQuarterAfterHours
        {
            get => _xp.DiminishHardAfterHours;
            set => _xp.DiminishHardAfterHours = value;
        }

        public void SetGameDay(int dayNumber) => _xp.SetGameDay(dayNumber);

        public void RegisterHandler(string typeId, IJobWorkHandler handler)
        {
            if (string.IsNullOrEmpty(typeId))
            {
                return;
            }

            if (handler == null)
            {
                _handlers.Remove(typeId);
                return;
            }

            _handlers[typeId] = handler;
            if (_posts != null)
            {
                _posts.BindHandlers();
            }
        }

        public JobId Post(in JobSpec spec)
        {
            if (spec.OwnerKind != (byte)OwnerKind.None && TryRebindOwner(in spec, out var rebound))
            {
                MarkAllDirty();
                return rebound;
            }

            var id = new JobId(_nextJobId++);
            var slot = AllocateSlot();
            var record = new JobRecord
            {
                Id = id,
                Spec = spec,
                State = JobState.Posted
            };

            _slots[slot] = record;
            _slotById[id.Value] = slot;
            _activeCount++;
            _spatial.Add(ColumnIndexOf(in spec), slot, spec.Position);

            if (!TryGetHandler(spec.TypeId, out _))
            {
                Log?.Invoke("Job " + id.Value + " has no handler for type '" + spec.TypeId + "'; it waits.");
            }

            JobStateChanged?.Invoke(id, JobState.Posted);
            MarkAllDirty();
            return id;
        }

        public bool Cancel(JobId id, string reason)
        {
            if (!TryGetRecord(id, out var record, out var slot))
            {
                return false;
            }

            ReleaseAllClaims(record, InterruptReason.Cancelled, false, true);
            SetState(record, JobState.Cancelled);
            RemoveRecord(record, slot);
            MarkAllDirty();
            return true;
        }

        public bool Complete(JobId id)
        {
            if (!TryGetRecord(id, out var record, out var slot))
            {
                return false;
            }

            var view = record.View();
            TryGetHandler(record.Spec.TypeId, out var handler);
            handler?.OnCompleted(in view);

            ReleaseAllClaims(record, InterruptReason.Cancelled, false, false);
            SetState(record, JobState.Done);
            RemoveRecord(record, slot);
            MarkAllDirty();
            return true;
        }

        public bool TryGetJob(JobId id, out JobView view)
        {
            if (TryGetRecord(id, out var record))
            {
                view = record.View();
                return true;
            }

            view = default;
            return false;
        }

        public void MarkDirty(long workerId) => _dirtyWorkers.Add(workerId);

        public void MarkAllDirty() => _allDirty = true;

        // The player edited a grid cell directly: wake that member so a new priority-1 job can preempt.
        public void NotifyProfileChanged(long workerId) => MarkDirty(workerId);

        // One call for the UI's cell edit: write the player bit and wake the member in the same step.
        public void SetPlayerPriority(long workerId, int columnIndex, int value)
        {
            if (workerId == 0L || (uint)columnIndex >= JobColumns.Count)
            {
                return;
            }

            _workerRefs.TryGetValue(workerId, out var worker);
            _profiles.GetOrCreate(workerId, worker?.SaveKey).SetByPlayer(columnIndex, value);
            MarkDirty(workerId);
        }

        internal bool TryGetRecord(JobId id, out JobRecord record)
        {
            record = null;
            return !id.IsNone &&
                   _slotById.TryGetValue(id.Value, out var slot) &&
                   TryReadSlot(slot, out record);
        }

        internal bool TryGetRecord(JobId id, out JobRecord record, out int slot)
        {
            record = null;
            slot = -1;
            if (id.IsNone || !_slotById.TryGetValue(id.Value, out slot))
            {
                return false;
            }

            return TryReadSlot(slot, out record);
        }

        internal bool TryGetHandler(string typeId, out IJobWorkHandler handler)
        {
            handler = null;
            return !string.IsNullOrEmpty(typeId) && _handlers.TryGetValue(typeId, out handler);
        }

        internal MemberJobProfile ProfileOf(IJobWorker worker) =>
            _profiles.GetOrCreate(worker.WorkerId, worker.SaveKey);

        internal static long OwnerKeyOf(in JobSpec spec) =>
            OwnerKey.Pack((OwnerKind)spec.OwnerKind, spec.OwnerId);

        internal static int ColumnIndexOf(in JobSpec spec)
        {
            var index = JobColumns.IndexOf(spec.ColumnId);
            if (index >= 0)
            {
                return index;
            }

            return JobColumns.IndexOf(JobColumns.ColumnOfType(spec.TypeId));
        }

        internal static string SkillKeyOf(in JobSpec spec)
        {
            if (!string.IsNullOrEmpty(spec.SkillKey))
            {
                return spec.SkillKey;
            }

            return JobColumns.SkillKeyOf(spec.ColumnId);
        }

        private readonly struct WorkerJobKey : IEquatable<WorkerJobKey>
        {
            private readonly long _workerId;
            private readonly long _jobId;

            public WorkerJobKey(long workerId, long jobId)
            {
                _workerId = workerId;
                _jobId = jobId;
            }

            public bool Equals(WorkerJobKey other) => _workerId == other._workerId && _jobId == other._jobId;

            public override bool Equals(object obj) => obj is WorkerJobKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (_workerId.GetHashCode() * 397) ^ _jobId.GetHashCode();
                }
            }
        }
    }
}
