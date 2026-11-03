// Board wiring for the jobs host: create the one board, forward the clock, build the policy context,
// route manual orders, release claims on Direct Control and own the save import/restore path.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.Environment;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        private void EnsureBoard()
        {
            if (_board != null)
            {
                return;
            }

            _board = new JobBoard();
            _travelCost = new NavMeshJobTravelCost();
            _board.TravelCost = _travelCost;
            _board.QuietHours = _quietHoursEnabled;
            _board.LabourXpPerGameHour = _labourXpPerGameHour;
            _board.LabourXpHalfAfterHours = _labourXpHalfAfterHours;
            _board.LabourXpQuarterAfterHours = _labourXpQuarterAfterHours;
            _board.ClaimChanged += OnClaimChanged;
            _board.JobStateChanged += OnJobStateChanged;
            _board.XpAwarded += OnXpAwarded;
            _board.Log += OnBoardLog;

            _poster = new LegacyProviderPoster(_board, _providers, taskBufferRefreshSeconds);
            _poster.RegisterHandlers();
            EnsureWorkHandlers();
            ApplyPendingOwnerHandlers();
            BoardReady?.Invoke(_board);
        }

        public void ForwardGameHoursAdvanced(float hours)
        {
            if (_board == null || hours <= 0f)
            {
                return;
            }

            _board.AdvanceWork(hours * 60f, _rosterWorkers);
            _board.TickPosture(GameEnvironment.Hour);
        }

        public void ForwardClockJumped(float hours, bool credit)
        {
            if (_board == null || hours <= 0f || !credit)
            {
                return;
            }

            _board.OnClockJumped(hours, _rosterWorkers);
        }

        private void OnClaimChanged(long workerId, JobId jobId)
        {
            if (_brainsByWorker.TryGetValue(workerId, out var brain))
            {
                brain.HandleClaimChanged(jobId);
            }

            NotifyChanged();
        }

        private void OnJobStateChanged(JobId id, JobState state)
        {
            _ = id;
            _ = state;
            NotifyChanged();
        }

        private void OnBoardLog(string message)
        {
            Debug.Log("[Jobs] " + message, this);
        }

        private void OnXpAwarded(long workerId, string skillKey, float xp)
        {
            if (_factsByWorker.TryGetValue(workerId, out var facts))
            {
                facts.AwardExperience(skillKey, xp);
            }
        }

        private void UpdatePolicyContext()
        {
            var hour = GameEnvironment.Hour;
            _board.SetGameDay(GameEnvironment.DayNumber);
            var leader = ResolveLeader();
            var leaderPosition = leader != null ? leader.transform.position : Vector3.zero;

            _policyContext.Hour = hour;
            _policyContext.IsNight = DayNightClockLogic.GetPhase(hour) == TimeOfDayPhase.Night;
            _policyContext.Posture = _board.Posture;
            _policyContext.QuietHours = _quietHoursEnabled;
            var hasBase = Zombera.Building.BaseAnchors.TryGetNearest(
                leaderPosition.x, leaderPosition.z, out var anchorX, out var anchorZ, out var radius);
            _policyContext.SetBase(hasBase, anchorX, anchorZ, radius);
            _policyContext.HasLeader = leader != null;
            _policyContext.LeaderPosition = new JobVec2(leaderPosition.x, leaderPosition.z);
        }

        private Unit ResolveLeader()
        {
            if (_leaderUnit == null && UnitManager.Instance != null)
            {
                _leaderUnit = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
            }

            return _leaderUnit;
        }

        private void OnSquadCommandIssued(SquadCommandIssuedEvent evt)
        {
            var kind = ToOrderKind(evt.CommandType);
            var ordered = 0;

            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is not SquadWorkerFacts facts || !IsOrderTarget(facts, evt))
                {
                    continue;
                }

                _board.Release(facts.WorkerId, InterruptReason.Ordered);
                facts.SetOrder(kind);
                facts.Member?.SetCommandState(evt.CommandType);
                ordered++;
            }

            if (ordered > 0)
            {
                NotifyChanged();
            }
        }

        private static bool IsOrderTarget(SquadWorkerFacts facts, in SquadCommandIssuedEvent evt)
        {
            if (facts?.Member == null)
            {
                return false;
            }

            if (!SquadManager.HasInstance)
            {
                return true;
            }

            var selected = SquadManager.Instance.SelectedMembers;
            for (var i = 0; i < selected.Count; i++)
            {
                if (ReferenceEquals(selected[i], facts.Member))
                {
                    return true;
                }
            }

            // The command system falls back to every member only when nothing is selected.
            return selected.Count == 0 && evt.MemberCount > 0;
        }

        private static OrderKind ToOrderKind(SquadCommandType commandType)
        {
            switch (commandType)
            {
                case SquadCommandType.Attack: return OrderKind.Attack;
                case SquadCommandType.HoldPosition: return OrderKind.Hold;
                case SquadCommandType.Defend: return OrderKind.Defend;
                case SquadCommandType.Follow: return OrderKind.Follow;
                default: return OrderKind.Move;
            }
        }

        private void UpdateOrderTimers()
        {
            var now = AbsoluteGameHour();
            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is not SquadWorkerFacts facts || !facts.IsOnOrders)
                {
                    continue;
                }

                if (!OrderReturnRule.AutoReturns(facts.CurrentOrder))
                {
                    continue;
                }

                if (!facts.OrderHasArrived && !IsMoving(facts))
                {
                    facts.MarkOrderArrived(now);
                }

                if (facts.OrderHasArrived &&
                    OrderReturnRule.IsDue(facts.CurrentOrder, facts.OrderArrivedAtGameHour, now))
                {
                    BackToWork(facts.Member);
                }
            }
        }

        private static bool IsMoving(SquadWorkerFacts facts)
        {
            var controller = facts.Member != null ? facts.Member.UnitController : null;
            return controller != null && (controller.IsMoving || controller.HasMoveTarget);
        }

        private static float AbsoluteGameHour() => (GameEnvironment.DayNumber * DaySchedule.HourCount) + GameEnvironment.Hour;

        public void BackToWork(SquadMember member)
        {
            if (member == null || !_factsByMember.TryGetValue(member, out var facts))
            {
                return;
            }

            if (!facts.IsOnOrders)
            {
                return;
            }

            facts.ClearOrder();
            member.ClearCommandState();
            _board.MarkDirty(facts.WorkerId);
            NotifyChanged();
        }

        public void ReleaseWorker(SquadMember member, InterruptReason reason)
        {
            if (member != null && _factsByMember.TryGetValue(member, out var facts))
            {
                _board.Release(facts.WorkerId, reason);
            }
        }

        public void MarkWorkerDirty(long workerId)
        {
            if (workerId != 0L)
            {
                _board.MarkDirty(workerId);
            }
        }

        public bool TryGetWorkerClaim(long workerId, out JobClaim claim) =>
            _board.TryGetClaim(workerId, out claim);

        public bool TryGetMemberProfile(long workerId, out MemberJobProfile profile) =>
            _board.Profiles.TryGet(workerId, out profile);

        public bool IsWorkerOnOrders(long workerId) =>
            _factsByWorker.TryGetValue(workerId, out var facts) && facts.IsOnOrders;

        public void RegisterHoldSource(Func<Unit, bool> source)
        {
            if (source != null && !_holdSources.Contains(source))
            {
                _holdSources.Add(source);
            }
        }

        public void UnregisterHoldSource(Func<Unit, bool> source)
        {
            if (source != null)
            {
                _holdSources.Remove(source);
            }
        }

        public bool IsHeldExternally(Unit unit)
        {
            if (unit == null)
            {
                return false;
            }

            for (var i = 0; i < _holdSources.Count; i++)
            {
                if (_holdSources[i] != null && _holdSources[i](unit))
                {
                    return true;
                }
            }

            return false;
        }

        public JobBoardSaveData CaptureBoard()
        {
            var data = _board?.Capture();
            if (data != null)
            {
                // The leader is a Player-role roster member, so its row is saved under its UnitId even
                // though PlayerSaveData carries no id. Record that key for the next load to adopt.
                data.leaderSaveKey = JobBoard.FindLeaderSaveKey(_rosterWorkers);
            }

            return data;
        }

        public void RestoreBoard(JobBoardSaveData data)
        {
            EnsureBoard();
            _board.Restore(data);
            // Restored jobs never raised JobStateChanged, so the tab's cached counts must be invalidated.
            _uiOpenCountsDirty = true;
            // The serialized host toggle stays authoritative for quiet hours.
            _board.QuietHours = _quietHoursEnabled;
            _poster?.ResetPostedState();
            ScheduleOwnerReconcile();
        }

        public void ImportLegacyProfiles(IReadOnlyList<WorkAssignmentProfile> legacyProfiles) =>
            ImportLegacyProfiles(legacyProfiles, manualPrioritiesEnabled);

        public void ImportLegacyProfiles(IReadOnlyList<WorkAssignmentProfile> legacyProfiles, bool manualPrioritiesEnabled)
        {
            EnsureBoard();
            if (legacyProfiles == null)
            {
                return;
            }

            var imported = new List<MemberJobProfile>(legacyProfiles.Count);
            for (var i = 0; i < legacyProfiles.Count; i++)
            {
                var profile = ImportLegacyProfile(legacyProfiles[i]);
                if (profile != null)
                {
                    imported.Add(profile);
                }
            }

            // The legacy flag is global, so it decides every imported row's mode (off = Simple).
            JobSaveMigration.ApplyLegacyMode(imported, manualPrioritiesEnabled);

            _uiOpenCountsDirty = true;
            ScheduleOwnerReconcile();
        }

        private MemberJobProfile ImportLegacyProfile(WorkAssignmentProfile legacy)
        {
            if (legacy == null)
            {
                return null;
            }

            var saveKey = ResolveLegacySaveKey(legacy.memberId);
            var types = LegacyJobTypeMap.All;
            var priorities = new int[types.Length];
            var names = new string[types.Length];
            for (var i = 0; i < types.Length; i++)
            {
                priorities[i] = (int)legacy.GetPriority(types[i]);
                names[i] = types[i].ToString();
            }

            var migration = JobSaveMigration.MigrateLegacyProfile(priorities, names);
            // Legacy rows have no schedule: the constructor's Any-time slots are the Any preset.
            var profile = new MemberJobProfile
            {
                Mode = PriorityMode.Numbers,
                LastSchedulePreset = SchedulePreset.AnyTime
            };
            migration.ApplyTo(profile);
            _board.Profiles.AddPending(saveKey, profile);
            return profile;
        }

        private static string ResolveLegacySaveKey(string memberId)
        {
            if (string.IsNullOrEmpty(memberId) || !SquadManager.HasInstance)
            {
                return memberId;
            }

            var matched = FindMemberByLegacyId(SquadManager.Instance.SquadMembers, memberId);
            if (matched == null || matched.Unit == null)
            {
                return memberId;
            }

            var unitId = matched.Unit.UnitId;
            return string.IsNullOrEmpty(unitId) ? memberId : unitId;
        }

        private static SquadMember FindMemberByLegacyId(IReadOnlyList<SquadMember> members, string memberId)
        {
            return FindMember(members, memberId, true) ?? FindMember(members, memberId, false);
        }

        private static SquadMember FindMember(
            IReadOnlyList<SquadMember> members,
            string memberId,
            bool byUnitId)
        {
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null)
                {
                    continue;
                }

                var candidate = byUnitId
                    ? (member.Unit != null ? member.Unit.UnitId : null)
                    : member.MemberId;
                if (string.Equals(candidate, memberId, StringComparison.Ordinal))
                {
                    return member;
                }
            }

            return null;
        }

        private void ScheduleOwnerReconcile()
        {
            _cancelUnclaimedOwnersPending = true;
            _posterPassAtRestore = _poster != null ? _poster.Passes : 0;
        }

        private void TryReconcileRestoredOwners()
        {
            if (!_cancelUnclaimedOwnersPending || _poster == null || _poster.Passes <= _posterPassAtRestore)
            {
                return;
            }

            _cancelUnclaimedOwnersPending = false;
            _board.CancelUnclaimedOwners();
        }
    }
}
