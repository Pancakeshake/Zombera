// Work tick: fatigue, work speed, handler ticks, progress, XP and the 2-game-hour no-progress block.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        // PLAN's older name for the same host seam.
        public void Tick(float gameMinutes, IReadOnlyList<IJobWorker> roster) => AdvanceWork(gameMinutes, roster);

        public void AdvanceWork(float gameMinutes, IReadOnlyList<IJobWorker> roster) =>
            AdvanceWork(gameMinutes, roster, in _lastContext);

        public void AdvanceWork(
            float gameMinutes,
            IReadOnlyList<IJobWorker> roster,
            in JobPolicyContext context)
        {
            if (roster == null || gameMinutes <= 0f)
            {
                return;
            }

            _lastContext = context;
            var hours = gameMinutes / 60f;
            ResetProgressFlags();
            AdvanceFatigue(roster, hours);

            for (var i = 0; i < roster.Count; i++)
            {
                var worker = roster[i];
                if (worker != null)
                {
                    AdvanceWorker(worker, gameMinutes);
                }
            }

            ApplyNoProgressTimers(hours);
        }

        public void OnClockJumped(float jumpedHours, IReadOnlyList<IJobWorker> roster)
        {
            if (roster == null)
            {
                return;
            }

            for (var i = 0; i < roster.Count; i++)
            {
                var worker = roster[i];
                if (worker == null)
                {
                    continue;
                }

                RememberWorker(worker);
                if (worker.IsSleeping)
                {
                    FatigueModel.CreditJump(ProfileOf(worker), jumpedHours, worker.IsInBed);
                }
            }

            for (var slot = 0; slot < _slots.Count; slot++)
            {
                var record = _slots[slot];
                if (record != null)
                {
                    record.HoursWithoutProgress = 0f;
                }
            }
        }

        private void AdvanceFatigue(IReadOnlyList<IJobWorker> roster, float hours)
        {
            for (var i = 0; i < roster.Count; i++)
            {
                var worker = roster[i];
                if (worker == null)
                {
                    continue;
                }

                RememberWorker(worker);
                var profile = ProfileOf(worker);
                var wasStopped = profile.FatigueStopped;
                FatigueModel.Advance(profile, hours, worker.IsSleeping, worker.IsInBed);

                // The scheduler clears a worker's dirty flag before it knows the claim attempt will fail, so a
                // member that stopped to rest has no flag left when rest ends. Re-wake it on that edge, or it
                // would recover below 0.7 and never claim again.
                if (wasStopped && !profile.FatigueStopped)
                {
                    MarkDirty(worker.WorkerId);
                }
            }
        }

        private void AdvanceWorker(IJobWorker worker, float gameMinutes)
        {
            if (!TryGetCurrentJob(worker.WorkerId, out var record))
            {
                return;
            }

            if (worker.IsHeldForCombat)
            {
                record.PausedThisTick = true;
                return;
            }

            // Keep claims: at Alert the claim stays on the job, but the tick stops here. No progress, no XP,
            // no eligibility check and no no-progress growth, so the job cannot block itself while paused.
            if (ThreatPostureModel.IsPausedFor(Posture, record.Spec.ColumnId))
            {
                record.PausedThisTick = true;
                return;
            }

            var profile = ProfileOf(worker);
            if (!FatigueModel.MayClaim(profile))
            {
                Release(worker.WorkerId, InterruptReason.ShiftEnd);
                return;
            }

            if (!worker.EligibleNow || !worker.IsAtWorkPoint || worker.IsSleeping)
            {
                return;
            }

            var claimIndex = record.IndexOfClaim(worker.WorkerId);
            if (claimIndex < 0 || !TryGetHandler(record.Spec.TypeId, out var handler))
            {
                return;
            }

            var view = record.View();
            var skillKey = SkillKeyOf(in record.Spec);
            var level = string.IsNullOrEmpty(skillKey) ? 0 : worker.LevelOf(skillKey);
            var dtWork = WorkSpeed.DtWork(
                gameMinutes,
                level,
                profile.Fatigue01,
                SkillCurve,
                worker.BodyWorkMultiplier);
            if (dtWork <= 0f)
            {
                return;
            }

            var result = handler.Tick(worker, in view, dtWork);
            switch (result)
            {
                case WorkResult.Continue:
                    ApplyProgress(record, worker, skillKey, dtWork);
                    break;
                case WorkResult.Retarget:
                    // Claim-time rules are re-checked on Retarget: a now-illegal point releases the claim.
                    if (!Retarget(record, worker, claimIndex, handler, in _lastContext))
                    {
                        return;
                    }

                    ApplyProgress(record, worker, skillKey, dtWork);
                    break;
                case WorkResult.Done:
                    // Standing jobs (guard/patrol) are never allowed to complete.
                    if (!record.Spec.IsStanding)
                    {
                        Complete(record.Id);
                    }

                    break;
            }
        }

        private void ApplyProgress(JobRecord record, IJobWorker worker, string skillKey, float dtWork)
        {
            if (!record.Spec.IsStanding)
            {
                var workAmount = record.Spec.WorkAmount > 0.01f ? record.Spec.WorkAmount : 0.01f;
                record.Progress01 += dtWork / workAmount;
                if (record.Progress01 > 1f)
                {
                    record.Progress01 = 1f;
                }

                if (record.State == JobState.Reserved)
                {
                    SetState(record, JobState.InProgress);
                }
            }

            record.ProgressedThisTick = true;
            record.HoursWithoutProgress = 0f;
            if (!record.Spec.HandlerAwardsXp)
            {
                AwardLabourXp(worker.WorkerId, in record.Spec, skillKey, dtWork);
            }
        }

        // Handlers that award their own XP set HandlerAwardsXp; the board must not double-award.
        private void AwardLabourXp(long workerId, in JobSpec spec, string skillKey, float dtWork)
        {
            var xp = _xp.Award(workerId, OwnerKeyOf(in spec), dtWork / 60f, dtWork);
            if (xp > 0f && !string.IsNullOrEmpty(skillKey))
            {
                XpAwarded?.Invoke(workerId, skillKey, xp);
            }
        }

        // A handler reports XP it already computed; the ledger is deliberately not consulted.
        public void ReportXp(long workerId, string skillKey, float xp)
        {
            if (xp <= 0f || string.IsNullOrEmpty(skillKey))
            {
                return;
            }

            XpAwarded?.Invoke(workerId, skillKey, xp);
        }

        private bool Retarget(
            JobRecord record,
            IJobWorker worker,
            int claimIndex,
            IJobWorkHandler handler,
            in JobPolicyContext context)
        {
            var view = record.View();
            if (!handler.TryGetWorkPoint(worker, in view, out var point, out var radius))
            {
                ClaimChanged?.Invoke(worker.WorkerId, record.Id);
                return true;
            }

            if (!PassesNightRuleAt(context, record.Spec.ColumnId, record.Spec.Outdoor, point, worker.WorkerId))
            {
                Release(worker.WorkerId, InterruptReason.NightDefer);
                return false;
            }

            var claim = record.Claims[claimIndex];
            claim.WorkPoint = point;
            claim.Radius = radius;
            record.Claims[claimIndex] = claim;
            ClaimChanged?.Invoke(worker.WorkerId, record.Id);
            return true;
        }

        private void ResetProgressFlags()
        {
            for (var slot = 0; slot < _slots.Count; slot++)
            {
                var record = _slots[slot];
                if (record != null)
                {
                    record.ProgressedThisTick = false;
                    record.PausedThisTick = false;
                }
            }
        }

        private void ApplyNoProgressTimers(float hours)
        {
            for (var slot = 0; slot < _slots.Count; slot++)
            {
                var record = _slots[slot];
                if (record == null ||
                    record.Spec.IsStanding ||
                    !record.HasClaims ||
                    record.ProgressedThisTick ||
                    record.PausedThisTick)
                {
                    continue;
                }

                record.HoursWithoutProgress += hours;
                if (record.HoursWithoutProgress < 2f || record.State == JobState.Blocked)
                {
                    continue;
                }

                ReleaseAllClaims(record, InterruptReason.Blocked, false, true);
                SetState(record, JobState.Blocked);
            }
        }
    }
}
