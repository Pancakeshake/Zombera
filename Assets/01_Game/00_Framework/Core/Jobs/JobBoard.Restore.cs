// Save restore: jobs come back Posted with zero claims, profiles wait for their SaveKey, ids stay monotonic.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        private string _restoredLeaderSaveKey = string.Empty;

        public void Restore(JobBoardSaveData data)
        {
            ResetState();
            NotifyHandlersRestored();
            _restoredLeaderSaveKey = string.Empty;
            if (data == null)
            {
                return;
            }

            data.EnsureCurrentVersion();
            _restoredLeaderSaveKey = string.IsNullOrWhiteSpace(data.leaderSaveKey)
                ? string.Empty
                : data.leaderSaveKey;
            _nextJobId = data.nextJobId > 0L ? data.nextJobId : 1L;
            RestoreJobs(data.jobs);
            RestorePosts(data);
            RestoreProfiles(data.profiles);
            _posture.Restore(data.posture, data.postureLastRaiseHour, null);
            _quietHours = data.quietHours;
            _allDirty = true;
        }

        // Called once after the load roster is rebuilt. The pending row waits under the leader's captured
        // UnitId, while the live player Unit has a new id, so adopt the row onto its worker and bind the
        // live id. An old save has no recorded key, so this is a no-op and the row stays as it was.
        public bool AdoptRestoredLeaderRow(long leaderWorkerId, string liveSaveKey)
        {
            if (leaderWorkerId == 0L || string.IsNullOrEmpty(_restoredLeaderSaveKey))
            {
                return false;
            }

            var savedKey = _restoredLeaderSaveKey;
            _restoredLeaderSaveKey = string.Empty;
            if (!_profiles.RebindWorker(leaderWorkerId, savedKey))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(liveSaveKey))
            {
                _profiles.BindSaveKey(leaderWorkerId, liveSaveKey);
            }

            return true;
        }

        private void RestoreJobs(List<JobSaveEntry> jobs)
        {
            if (jobs == null)
            {
                return;
            }

            for (var i = 0; i < jobs.Count; i++)
            {
                RestoreJob(jobs[i]);
            }
        }

        private void RestoreJob(JobSaveEntry entry)
        {
            if (entry == null || entry.id <= 0L || _slotById.ContainsKey(entry.id))
            {
                return;
            }

            var spec = new JobSpec
            {
                TypeId = entry.typeId,
                ColumnId = entry.columnId,
                Position = new JobVec2(entry.posX, entry.posZ),
                RectSize = new JobVec2(entry.rectX, entry.rectZ),
                Radius = entry.radius,
                WorkAmount = entry.workAmount,
                SkillKey = entry.skillKey,
                MinLevel = entry.minLevel,
                RequiredItems = entry.requiredItems,
                StationId = entry.stationId,
                OwnerKind = (byte)OwnerKey.KindOf(entry.ownerKey),
                OwnerId = OwnerKey.IdOf(entry.ownerKey),
                MaxWorkers = entry.maxWorkers,
                Noise = entry.noise,
                Outdoor = entry.outdoor,
                Repeat = entry.repeat,
                HandlerAwardsXp = entry.handlerAwardsXp,
                PriorityBias = entry.priorityBias
            };

            var slot = AllocateSlot();
            var record = new JobRecord
            {
                Id = new JobId(entry.id),
                Spec = spec,
                State = JobState.Posted,
                Progress01 = Clamp01(entry.progress01),
                AwaitingOwner = spec.OwnerKind != (byte)OwnerKind.None &&
                                spec.OwnerKind != (byte)OwnerKind.Board
            };

            _slots[slot] = record;
            _slotById[entry.id] = slot;
            _activeCount++;
            _spatial.Add(ColumnIndexOf(in spec), slot, spec.Position);
            if (entry.id >= _nextJobId)
            {
                _nextJobId = entry.id + 1L;
            }
        }

        private void RestoreProfiles(List<MemberProfileSaveEntry> profiles)
        {
            if (profiles == null)
            {
                return;
            }

            for (var i = 0; i < profiles.Count; i++)
            {
                var entry = profiles[i];
                if (entry == null || string.IsNullOrEmpty(entry.saveKey))
                {
                    continue;
                }

                _profiles.AddPending(entry.saveKey, ToProfile(entry));
            }
        }

        private static MemberJobProfile ToProfile(MemberProfileSaveEntry entry)
        {
            var playerSet = (ushort)entry.playerSetMask;
            var profile = new MemberJobProfile
            {
                Mode = entry.mode,
                Leash = entry.leash,
                Fatigue01 = Clamp01(entry.fatigue),
                LastPreset = SanitizePreset(entry.lastPreset),
                LastSchedulePreset = SanitizeSchedulePreset(entry.schedulePreset),
                AlertResponse = SanitizeAlertResponse(entry.alertResponse)
            };

            for (var i = 0; i < JobColumns.Count; i++)
            {
                var saved = entry.priorities != null && i < entry.priorities.Length;
                if (!saved)
                {
                    // A row written before this column existed gets the new-member default, and is never
                    // recorded as player-set: an old save must not turn the column off for good.
                    playerSet &= (ushort)~(1 << i);
                }

                var value = saved ? entry.priorities[i] : PriorityDefaults.DefaultForUnskilled(i);
                profile.Priorities[i] = ClampPriority(value, (playerSet & (1 << i)) != 0);
            }

            profile.PlayerSetMask = playerSet;

            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                var value = entry.schedule != null && hour < entry.schedule.Length ? entry.schedule[hour] : 0;
                profile.Schedule[hour] = ClampSlot(value);
            }

            // A save written before the preset field existed defaults to Custom; all-Any slots are the Any preset.
            if (profile.LastSchedulePreset == SchedulePreset.Custom && DaySchedule.IsAnyTime(profile.Schedule))
            {
                profile.LastSchedulePreset = SchedulePreset.AnyTime;
            }

            profile.FatigueStopped = profile.Fatigue01 >= FatigueModel.StopThreshold;
            return profile;
        }

        private void NotifyHandlersRestored()
        {
            foreach (var handler in _handlers.Values)
            {
                (handler as IJobRestoreListener)?.OnBoardRestored();
            }
        }

        private void ResetState()
        {
            _slots.Clear();
            _freeSlots.Clear();
            _slotById.Clear();
            _workerToJob.Clear();
            _workerRefs.Clear();
            _lastPositions.Clear();
            _dirtyWorkers.Clear();
            _unreachableUntil.Clear();
            _spatial.Clear();
            _profiles.Clear();
            _xp.Clear();
            Posts.Clear();
            _posture.Restore(ThreatPosture.Calm, 0f, null);
            _nextJobId = 1L;
            _activeCount = 0;
            _schedulerCursor = 0;
            _schedulerTicks = 0;
            _allDirty = true;
            _quietHours = false;
        }

        private static byte ClampPriority(int value, bool playerSet)
        {
            var clamped = ClampPriority(value);
            // A saved 1 is trusted only when its WasSetByPlayer bit survived with it.
            if (clamped == 1 && !playerSet)
            {
                return 2;
            }

            return clamped;
        }

        private static byte ClampPriority(int value)
        {
            if (value < 0)
            {
                return 0;
            }

            return value > 4 ? (byte)4 : (byte)value;
        }

        private static ScheduleSlot ClampSlot(int value)
        {
            if (value < 0)
            {
                return ScheduleSlot.Any;
            }

            return value > 3 ? ScheduleSlot.Sleep : (ScheduleSlot)value;
        }

        private static AlertResponse SanitizeAlertResponse(AlertResponse value)
        {
            // An unknown value from a newer/older build is the safe default, never Fight by accident.
            return value == AlertResponse.Fight ? AlertResponse.Fight : AlertResponse.FallBack;
        }

        private static byte SanitizePreset(JobPreset preset)
        {
            var value = (int)preset;
            return value >= (int)JobPreset.Builder && value <= (int)JobPreset.Custom
                ? (byte)value
                : (byte)JobPreset.Suggested;
        }

        private static SchedulePreset SanitizeSchedulePreset(SchedulePreset preset)
        {
            var value = (int)preset;
            return value >= (int)SchedulePreset.Custom && value <= (int)SchedulePreset.AnyTime
                ? preset
                : SchedulePreset.Custom;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }
    }
}
