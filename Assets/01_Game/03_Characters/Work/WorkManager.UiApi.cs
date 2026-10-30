// Read/write API for the Jobs tab. Everything the grid needs without reaching into the board: roster,
// cells, mode, presets, leash, schedule, status, open-job counts and one coalesced Changed event.
using System;
using System.Collections.Generic;
using Zombera.Characters.DirectControl;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    /// <summary>One row of the roster snapshot handed to the Jobs tab.</summary>
    public readonly struct UiRosterMember
    {
        public readonly SquadMember Member;
        public readonly long WorkerId;
        public readonly string Name;
        public readonly bool IsLeader;

        public UiRosterMember(SquadMember member, long workerId, string name, bool isLeader)
        {
            Member = member;
            WorkerId = workerId;
            Name = name;
            IsLeader = isLeader;
        }
    }

    /// <summary>Live status for one member row, already resolved against the board.</summary>
    public readonly struct UiWorkerStatus
    {
        public readonly bool HasClaim;
        public readonly bool OnOrders;
        public readonly bool Asleep;
        public readonly bool Blocked;
        public readonly bool DirectControl;
        public readonly int ColumnIndex;
        public readonly float Progress01;

        public UiWorkerStatus(
            bool hasClaim,
            bool onOrders,
            bool asleep,
            bool blocked,
            bool directControl,
            int columnIndex,
            float progress01)
        {
            HasClaim = hasClaim;
            OnOrders = onOrders;
            Asleep = asleep;
            Blocked = blocked;
            DirectControl = directControl;
            ColumnIndex = columnIndex;
            Progress01 = progress01;
        }

        public bool Working => HasClaim && !Blocked && !Asleep && !OnOrders && !DirectControl;
    }

    public sealed partial class WorkManager
    {
        private static readonly string[] _columnLabels =
        {
            "Guard", "Patrol", "Medic", "Construct", "Repair", "Landscape", "Craft", "Cook", "Haul", "Scavenge"
        };

        private readonly int[] _uiOpenJobCounts = new int[JobColumns.Count];
        private bool _uiHooked;
        private bool _uiChangedPending;
        private bool _uiOpenCountsDirty = true;

        /// <summary>Raised at most once per frame after any board/profile change.</summary>
        public event Action Changed;

        public static string ColumnLabelAt(int columnIndex) =>
            (uint)columnIndex < _columnLabels.Length ? _columnLabels[columnIndex] : null;

        /// <summary>Fills <paramref name="into" /> with the current roster in tab order (no allocation but the list).</summary>
        public int CopyRoster(List<UiRosterMember> into)
        {
            EnsureUiHooked();
            if (into == null)
            {
                return 0;
            }

            into.Clear();
            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is not SquadWorkerFacts facts || facts.Member == null)
                {
                    continue;
                }

                var member = facts.Member;
                var name = member.Unit != null ? member.Unit.name : member.name;
                into.Add(new UiRosterMember(member, facts.WorkerId, name, facts.IsPlayerLeader));
            }

            return into.Count;
        }

        public bool TryGetWorkerId(SquadMember member, out long workerId)
        {
            workerId = 0L;
            return member != null && _factsByMember.TryGetValue(member, out var facts) &&
                   (workerId = facts.WorkerId) != 0L;
        }

        public int GetCell(long workerId, int columnIndex)
        {
            var profile = UiProfile(workerId);
            return profile != null && (uint)columnIndex < JobColumns.Count ? profile.Priorities[columnIndex] : 0;
        }

        public bool IsCellPlayerSet(long workerId, int columnIndex)
        {
            var profile = UiProfile(workerId);
            return profile != null && profile.IsPlayerSet(columnIndex);
        }

        /// <summary>Click write. Always a player set, so a 1 keeps the PlayerSet bit.</summary>
        public void SetCellByPlayer(long workerId, int columnIndex, int value)
        {
            if (_board == null || workerId == 0L || (uint)columnIndex >= JobColumns.Count)
            {
                return;
            }

            _board.SetPlayerPriority(workerId, columnIndex, PriorityCellRules.ClampStored(value));
            NotifyChanged();
        }

        /// <summary>Shift-click: writes every non-leader row in the column. Returns the number of members written.</summary>
        public int FillColumn(int columnIndex, int value)
        {
            if (_board == null || (uint)columnIndex >= JobColumns.Count)
            {
                return 0;
            }

            var clamped = PriorityCellRules.ClampStored(value);
            var writes = 0;
            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is not SquadWorkerFacts facts || facts.IsPlayerLeader)
                {
                    continue;
                }

                _board.SetPlayerPriority(facts.WorkerId, columnIndex, clamped);
                writes++;
            }

            if (writes > 0)
            {
                NotifyChanged();
            }

            return writes;
        }

        public PriorityMode GetMode(long workerId) => UiProfile(workerId)?.Mode ?? PriorityMode.Numbers;

        public void SetMode(long workerId, PriorityMode mode)
        {
            var profile = UiProfile(workerId, true);
            if (profile == null)
            {
                return;
            }

            profile.Mode = mode;
            _board.NotifyProfileChanged(workerId);
            NotifyChanged();
        }

        /// <summary>The preset that produced the row's current values; Custom after a player edit.</summary>
        public JobPreset GetPreset(long workerId)
        {
            var profile = UiProfile(workerId);
            if (profile == null)
            {
                return JobPreset.Suggested;
            }

            var value = (int)profile.LastPreset;
            return value >= (int)JobPreset.Builder && value <= (int)JobPreset.Custom
                ? (JobPreset)profile.LastPreset
                : JobPreset.Suggested;
        }

        public void ApplyPreset(long workerId, JobPreset preset)
        {
            var profile = UiProfile(workerId, true);
            if (profile == null)
            {
                return;
            }

            _factsByWorker.TryGetValue(workerId, out var facts);
            // "Suggested" is an explicit reset: drop the old player bits first so the rule really re-runs.
            if (preset == JobPreset.Suggested)
            {
                profile.PlayerSetMask = 0;
            }

            PriorityDefaults.ApplyPreset(preset, facts, _rosterWorkers, profile);
            _board.NotifyProfileChanged(workerId);
            NotifyChanged();
        }

        public RangeLeash GetLeash(long workerId) => UiProfile(workerId)?.Leash ?? RangeLeash.Base;

        public void SetLeash(long workerId, RangeLeash leash)
        {
            var profile = UiProfile(workerId, true);
            if (profile == null)
            {
                return;
            }

            profile.Leash = leash;
            _board.NotifyProfileChanged(workerId);
            NotifyChanged();
        }

        /// <summary>Returns a copy so the caller cannot mutate the profile's live schedule.</summary>
        public ScheduleSlot[] GetSchedule(long workerId)
        {
            var profile = UiProfile(workerId);
            if (profile == null)
            {
                return DaySchedule.AnyTime();
            }

            var copy = new ScheduleSlot[DaySchedule.HourCount];
            Array.Copy(profile.Schedule, copy, DaySchedule.HourCount);
            return copy;
        }

        public void SetSchedule(long workerId, ScheduleSlot[] schedule)
        {
            var profile = UiProfile(workerId, true);
            if (profile == null || schedule == null || schedule.Length < DaySchedule.HourCount)
            {
                return;
            }

            Array.Copy(schedule, profile.Schedule, DaySchedule.HourCount);
            _board.NotifyProfileChanged(workerId);
            NotifyChanged();
        }

        public void ApplySchedulePreset(long workerId, int preset)
        {
            switch (preset)
            {
                case 0:
                    SetSchedule(workerId, DaySchedule.DayShift());
                    break;
                case 1:
                    SetSchedule(workerId, DaySchedule.NightWatch());
                    break;
                default:
                    SetSchedule(workerId, DaySchedule.AnyTime());
                    break;
            }
        }

        public UiWorkerStatus GetStatus(long workerId)
        {
            if (!_factsByWorker.TryGetValue(workerId, out var facts))
            {
                return default;
            }

            var onOrders = facts.IsOnOrders;
            var asleep = facts.IsSleeping;
            var direct = DirectControlRegistry.IsDirectlyControlled(facts.Unit);
            var hasClaim = false;
            var blocked = false;
            var column = -1;
            var progress = 0f;

            if (_board.TryGetClaim(workerId, out var claim) && _board.TryGetJob(claim.Id, out var view))
            {
                hasClaim = true;
                blocked = view.State == JobState.Blocked;
                progress = view.Progress01;
                column = JobColumns.IndexOf(JobColumns.ColumnOfType(view.TypeId));
            }

            return new UiWorkerStatus(hasClaim, onOrders, asleep, blocked, direct, column, progress);
        }

        public void BackToWork(long workerId)
        {
            if (_factsByWorker.TryGetValue(workerId, out var facts))
            {
                BackToWork(facts.Member);
            }
        }

        public ThreatPosture Posture => _board != null ? _board.Posture : ThreatPosture.Calm;

        public bool QuietHours
        {
            get => _quietHoursEnabled;
            set => SetQuietHours(value);
        }

        public void SetQuietHours(bool enabled)
        {
            _quietHoursEnabled = enabled;
            if (_board != null)
            {
                _board.QuietHours = enabled;
            }

            NotifyChanged();
        }

        /// <summary>Live posted jobs in a column (cached; recomputed on the next coalesced flush after a board change).</summary>
        public int OpenJobCount(int columnIndex)
        {
            EnsureUiHooked();
            if (_uiOpenCountsDirty)
            {
                RecomputeOpenJobCounts();
            }

            return (uint)columnIndex < _uiOpenJobCounts.Length ? _uiOpenJobCounts[columnIndex] : 0;
        }

        public bool CanUseColumn(long workerId, int columnIndex)
        {
            if (!_factsByWorker.TryGetValue(workerId, out var facts))
            {
                return false;
            }

            var columnId = JobColumns.IdAt(columnIndex);
            return columnId != null && facts.CanUseColumn(columnId);
        }

        public int ColumnSkillLevel(long workerId, int columnIndex)
        {
            if (!_factsByWorker.TryGetValue(workerId, out var facts))
            {
                return 0;
            }

            var skillKey = JobColumns.SkillKeyAt(columnIndex);
            return string.IsNullOrEmpty(skillKey) ? 0 : facts.LevelOf(skillKey);
        }

        private MemberJobProfile UiProfile(long workerId, bool create = false)
        {
            if (_board == null || workerId == 0L)
            {
                return null;
            }

            if (_board.Profiles.TryGet(workerId, out var profile))
            {
                return profile;
            }

            if (!create || !_factsByWorker.TryGetValue(workerId, out var facts))
            {
                return null;
            }

            return _board.Profiles.GetOrCreate(workerId, facts.SaveKey);
        }

        private void EnsureUiHooked()
        {
            if (_uiHooked || _board == null)
            {
                return;
            }

            _uiHooked = true;
            _board.JobStateChanged += OnUiBoardChanged;
            _board.ClaimChanged += OnUiClaimChanged;
        }

        private void OnUiBoardChanged(JobId id, JobState state)
        {
            _ = id;
            _ = state;
            _uiOpenCountsDirty = true;
        }

        private void OnUiClaimChanged(long workerId, JobId id)
        {
            _ = workerId;
            _ = id;
            _uiOpenCountsDirty = true;
        }

        /// <summary>Called once per frame from Update; converts a burst of events into one notification.</summary>
        private void FlushUiChanged()
        {
            if (_uiChangedPending)
            {
                _uiChangedPending = false;
                if (_uiOpenCountsDirty)
                {
                    RecomputeOpenJobCounts();
                }

                WorkStateChanged?.Invoke();
                Changed?.Invoke();
            }
            else if (_uiOpenCountsDirty)
            {
                RecomputeOpenJobCounts();
            }
        }

        private void RecomputeOpenJobCounts()
        {
            _uiOpenCountsDirty = false;
            for (var i = 0; i < _uiOpenJobCounts.Length; i++)
            {
                _uiOpenJobCounts[i] = 0;
            }

            if (_board == null)
            {
                return;
            }

            // The board exposes no job enumeration; Capture() is its only full read. This runs on a board
            // change, never per frame, and the result is cached until the next change.
            var data = _board.Capture();
            for (var i = 0; i < data.jobs.Count; i++)
            {
                var entry = data.jobs[i];
                var column = JobColumns.IndexOf(entry.columnId);
                if (column < 0)
                {
                    column = JobColumns.IndexOf(JobColumns.ColumnOfType(entry.typeId));
                }

                if ((uint)column < JobColumns.Count)
                {
                    _uiOpenJobCounts[column]++;
                }
            }
        }
    }
}
