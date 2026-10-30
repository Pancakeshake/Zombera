// Serializable v1 save DTO for the board: jobs, profiles, posture and quiet hours (reservations excluded).
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    [Serializable]
    public sealed class JobBoardSaveData
    {
        public int version = 1;
        public long nextJobId;
        public List<JobSaveEntry> jobs = new();
        public List<MemberProfileSaveEntry> profiles = new();
        public ThreatPosture posture;
        public float postureLastRaiseHour;
        public bool quietHours;
    }

    [Serializable]
    public sealed class JobSaveEntry
    {
        public long id;
        public string typeId;
        public string columnId;
        public long ownerKey;
        public float progress01;
        public JobState state;

        // Every JobSpec field needed to re-post the job.
        public float posX;
        public float posZ;
        public float rectX;
        public float rectZ;
        public float radius;
        public float workAmount;
        public string skillKey;
        public int minLevel;
        public string[] requiredItems;
        public string stationId;
        public int maxWorkers;
        public NoiseClass noise;
        public bool outdoor;
        public bool repeat;
        public bool handlerAwardsXp;
        public int priorityBias;
    }

    [Serializable]
    public sealed class MemberProfileSaveEntry
    {
        public string saveKey;
        public int[] priorities = new int[JobColumns.Count];
        public int playerSetMask;
        public PriorityMode mode;
        public RangeLeash leash;
        public int[] schedule = new int[DaySchedule.HourCount];
        public float fatigue;

        // Absent in old saves, where the initializer below reads as Suggested.
        public JobPreset lastPreset = JobPreset.Suggested;
    }
}
