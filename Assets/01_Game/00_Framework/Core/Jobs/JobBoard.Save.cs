// Save capture and owner re-registration: profiles are written by SaveKey, jobs by id, claims never saved.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        public JobBoardSaveData Capture()
        {
            var data = new JobBoardSaveData
            {
                version = JobBoardSaveData.CurrentVersion,
                nextJobId = _nextJobId,
                posture = _posture.Posture,
                postureLastRaiseHour = _posture.LastRaiseHour,
                quietHours = _quietHours
            };

            for (var slot = 0; slot < _slots.Count; slot++)
            {
                var record = _slots[slot];
                if (record != null)
                {
                    data.jobs.Add(ToSaveEntry(record));
                }
            }

            CapturePosts(data);
            CaptureProfiles(data);
            return data;
        }

        // The leader (the Player-role unit) may keep a profile under its captured UnitId. Record that
        // key with the board so a load can adopt the pending row even though the live player gets a new
        // UnitId. The caller supplies the live roster; the board never reads a Unit itself.
        public static string FindLeaderSaveKey(IReadOnlyList<IJobWorker> roster)
        {
            if (roster == null)
            {
                return string.Empty;
            }

            for (var i = 0; i < roster.Count; i++)
            {
                var worker = roster[i];
                if (worker != null && worker.IsPlayerLeader)
                {
                    return worker.SaveKey ?? string.Empty;
                }
            }

            return string.Empty;
        }

        public void CancelUnclaimedOwners()
        {
            for (var slot = 0; slot < _slots.Count; slot++)
            {
                var record = _slots[slot];
                if (record == null || !record.AwaitingOwner)
                {
                    continue;
                }

                var id = record.Id;
                var typeId = record.Spec.TypeId;
                var ownerKey = OwnerKeyOf(record.Spec);
                Cancel(id, "owner did not re-register");
                Log?.Invoke(
                    "Job " + id.Value + " ('" + typeId + "') owner " + ownerKey +
                    " did not re-register; cancelled.");
            }
        }

        private static JobSaveEntry ToSaveEntry(JobRecord record)
        {
            var spec = record.Spec;
            return new JobSaveEntry
            {
                id = record.Id.Value,
                typeId = spec.TypeId,
                columnId = spec.ColumnId,
                ownerKey = OwnerKeyOf(in spec),
                progress01 = record.Progress01,
                state = record.State,
                posX = spec.Position.X,
                posZ = spec.Position.Z,
                rectX = spec.RectSize.X,
                rectZ = spec.RectSize.Z,
                radius = spec.Radius,
                workAmount = spec.WorkAmount,
                skillKey = spec.SkillKey,
                minLevel = spec.MinLevel,
                requiredItems = spec.RequiredItems,
                stationId = spec.StationId,
                maxWorkers = spec.MaxWorkers,
                noise = spec.Noise,
                outdoor = spec.Outdoor,
                repeat = spec.Repeat,
                handlerAwardsXp = spec.HandlerAwardsXp,
                priorityBias = spec.PriorityBias
            };
        }

        private void CaptureProfiles(JobBoardSaveData data)
        {
            var workerIds = new List<long>();
            _profiles.CopyWorkerIds(workerIds);
            workerIds.Sort();

            for (var i = 0; i < workerIds.Count; i++)
            {
                var workerId = workerIds[i];
                if (!_profiles.TryGet(workerId, out var profile) ||
                    !_profiles.TryGetSaveKey(workerId, out var saveKey))
                {
                    saveKey = ResolveSaveKey(workerId);
                }

                if (string.IsNullOrEmpty(saveKey))
                {
                    continue;
                }

                data.profiles.Add(ToSaveEntry(saveKey, profile));
            }

            CapturePendingProfiles(data);
        }

        // Restored profiles have no session worker id yet; keep them in the save so restore->capture is lossless.
        private void CapturePendingProfiles(JobBoardSaveData data)
        {
            var saveKeys = new List<string>();
            _profiles.CopyPendingSaveKeys(saveKeys);
            saveKeys.Sort(StringComparer.Ordinal);
            for (var i = 0; i < saveKeys.Count; i++)
            {
                if (_profiles.TryGetPending(saveKeys[i], out var profile))
                {
                    data.profiles.Add(ToSaveEntry(saveKeys[i], profile));
                }
            }
        }

        private string ResolveSaveKey(long workerId)
        {
            if (!_workerRefs.TryGetValue(workerId, out var worker) ||
                string.IsNullOrEmpty(worker.SaveKey))
            {
                return null;
            }

            _profiles.BindSaveKey(workerId, worker.SaveKey);
            return worker.SaveKey;
        }

        private static MemberProfileSaveEntry ToSaveEntry(string saveKey, MemberJobProfile profile)
        {
            var entry = new MemberProfileSaveEntry
            {
                saveKey = saveKey,
                playerSetMask = profile.PlayerSetMask,
                mode = profile.Mode,
                leash = profile.Leash,
                fatigue = profile.Fatigue01,
                lastPreset = (JobPreset)profile.LastPreset,
                schedulePreset = profile.LastSchedulePreset,
                alertResponse = profile.AlertResponse
            };

            for (var i = 0; i < JobColumns.Count; i++)
            {
                entry.priorities[i] = profile.Priorities[i];
            }

            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                entry.schedule[hour] = (int)profile.Schedule[hour];
            }

            return entry;
        }
    }
}
