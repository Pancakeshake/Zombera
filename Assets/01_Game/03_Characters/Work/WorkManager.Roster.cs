// Roster cache for the jobs host. Rebuilt on SquadRosterChangedEvent, never by a scene sweep: one
// SquadWorkerFacts per member, default profiles generated once, and one WorkerBrain ensured per member.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        private readonly List<SquadMember> _pruneScratch = new();

        public void RefreshRosterFromSquad() => RebuildRosterFromSquad();

        private void RebuildRosterFromSquad()
        {
            EnsureBoard();

            if (!SquadManager.HasInstance)
            {
                ClearRoster();
                return;
            }

            var members = SquadManager.Instance.SquadMembers;
            _rosterWorkers.Clear();
            for (var i = 0; i < members.Count; i++)
            {
                if (members[i] == null)
                {
                    continue;
                }

                var facts = GetOrCreateFacts(members[i]);
                if (facts != null)
                {
                    _rosterWorkers.Add(facts);
                }
            }

            PruneMissingFacts(members);
            EnsureProfilesAndBrains();
            TryAdoptRestoredLeaderRow();
            _board.MarkAllDirty();
            NotifyChanged();
        }

        // JobSaveProvider restores the board before the roster rebuild; the recorded leader key waits
        // here until a Player-role worker exists, then the pending row moves onto that live worker.
        private void TryAdoptRestoredLeaderRow()
        {
            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is SquadWorkerFacts facts && facts.IsPlayerLeader)
                {
                    _board.AdoptRestoredLeaderRow(facts.WorkerId, facts.SaveKey);
                    return;
                }
            }
        }

        private SquadWorkerFacts GetOrCreateFacts(SquadMember member)
        {
            member.RefreshReferences();
            if (_factsByMember.TryGetValue(member, out var existing))
            {
                RebindExistingFacts(existing, member);
                return existing;
            }

            var facts = new SquadWorkerFacts(this, member, _nextWorkerId++, ResolveSaveKey(member));
            _factsByMember[member] = facts;
            _factsByWorker[facts.WorkerId] = facts;
            return facts;
        }

        // PlayerSaveProvider restores UnitId after the first roster build, so an existing facts object can
        // still carry the pre-restore GUID. This runs on a roster event, never per frame, and leaves the
        // member's claim on the board alone. A missing UnitId never rebinds to the MemberId fallback.
        private void RebindExistingFacts(SquadWorkerFacts facts, SquadMember member)
        {
            var unit = member != null ? member.Unit : null;
            if (unit == null || string.IsNullOrEmpty(unit.UnitId))
            {
                return;
            }

            if (facts.RebindSaveKey(unit.UnitId))
            {
                _board.Profiles.RebindWorker(facts.WorkerId, unit.UnitId);
            }
        }

        private static string ResolveSaveKey(SquadMember member)
        {
            var unit = member != null ? member.Unit : null;
            if (unit != null && !string.IsNullOrEmpty(unit.UnitId))
            {
                return unit.UnitId;
            }

            return member != null ? member.MemberId : null;
        }

        private void PruneMissingFacts(IReadOnlyList<SquadMember> members)
        {
            _pruneScratch.Clear();
            foreach (var pair in _factsByMember)
            {
                if (!Contains(members, pair.Key))
                {
                    _pruneScratch.Add(pair.Key);
                }
            }

            for (var i = 0; i < _pruneScratch.Count; i++)
            {
                var member = _pruneScratch[i];
                if (!_factsByMember.TryGetValue(member, out var facts))
                {
                    continue;
                }

                _board.Release(facts.WorkerId, InterruptReason.Died);
                _factsByMember.Remove(member);
                _factsByWorker.Remove(facts.WorkerId);
                _brainsByWorker.Remove(facts.WorkerId);
                _profiles.Remove(member.MemberId);
            }
        }

        private static bool Contains(IReadOnlyList<SquadMember> members, SquadMember member)
        {
            for (var i = 0; i < members.Count; i++)
            {
                if (ReferenceEquals(members[i], member))
                {
                    return true;
                }
            }

            return false;
        }

        private void EnsureProfilesAndBrains()
        {
            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is not SquadWorkerFacts facts)
                {
                    continue;
                }

                EnsureProfile(facts);
                EnsureWorkerBrain(facts.Member);
                RegisterBrainFor(facts);
                GetOrCreateProfile(facts.Member);
            }
        }

        private void EnsureProfile(SquadWorkerFacts facts)
        {
            var hadProfile = _board.Profiles.TryGet(facts.WorkerId, out _) ||
                             _board.Profiles.TryGetPending(facts.SaveKey, out _);
            var profile = _board.Profiles.GetOrCreate(facts.WorkerId, facts.SaveKey);
            if (hadProfile)
            {
                return;
            }

            // P3 owns Simple/Numbers; the current Jobs tab writes the 1-9 numbers view.
            profile.Mode = PriorityMode.Numbers;
            PriorityDefaults.Generate(facts, _rosterWorkers, profile);
        }

        public static void EnsureWorkerBrain(SquadMember member)
        {
            if (member == null || member.GetComponent<WorkerBrain>() != null)
            {
                return;
            }

            member.gameObject.AddComponent<WorkerBrain>();
        }

        private void RegisterBrainFor(SquadWorkerFacts facts)
        {
            var brain = facts.Member != null ? facts.Member.GetComponent<WorkerBrain>() : null;
            if (brain == null)
            {
                return;
            }

            brain.Bind(facts.WorkerId);
            _brainsByWorker[facts.WorkerId] = brain;
        }

        public void RegisterWorkerBrain(WorkerBrain brain)
        {
            if (brain?.Member == null || !_factsByMember.TryGetValue(brain.Member, out var facts))
            {
                return;
            }

            brain.Bind(facts.WorkerId);
            _brainsByWorker[facts.WorkerId] = brain;
        }

        public void UnregisterWorkerBrain(WorkerBrain brain)
        {
            if (brain == null)
            {
                return;
            }

            var found = 0L;
            foreach (var pair in _brainsByWorker)
            {
                if (ReferenceEquals(pair.Value, brain))
                {
                    found = pair.Key;
                    break;
                }
            }

            if (found != 0L)
            {
                _brainsByWorker.Remove(found);
            }
        }

        private void ClearRoster()
        {
            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is SquadWorkerFacts facts)
                {
                    _board.Release(facts.WorkerId, InterruptReason.Died);
                }
            }

            _rosterWorkers.Clear();
            _factsByMember.Clear();
            _factsByWorker.Clear();
            _brainsByWorker.Clear();
        }
    }
}
