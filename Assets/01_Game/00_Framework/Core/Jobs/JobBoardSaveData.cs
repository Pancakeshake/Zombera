// Serializable save DTO for the board: jobs, profiles, posture, quiet hours and the standing-post
// registry (posts, patrol routes and their cursors); reservations are never saved.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    [Serializable]
    public sealed class JobBoardSaveData
    {
        // 2 adds guardPosts/patrolRoutes/patrolCursors; a 0/1 save migrates to empty lists.
        public const int CurrentVersion = 2;

        public int version = CurrentVersion;
        public long nextJobId;
        public List<JobSaveEntry> jobs = new();
        public List<MemberProfileSaveEntry> profiles = new();
        public List<GuardPostSaveEntry> guardPosts = new();
        public List<PatrolRouteSaveEntry> patrolRoutes = new();
        public List<PatrolCursorSaveEntry> patrolCursors = new();
        public ThreatPosture posture;
        public float postureLastRaiseHour;
        public bool quietHours;

        // The leader's saved SaveKey (its captured UnitId). Absent in old saves, where the initializer
        // below reads as empty and restore keeps the previous behaviour of leaving the row pending.
        public string leaderSaveKey = string.Empty;

        // Old saves have no standing-post data: leave them empty rather than inheriting a later default.
        public void EnsureCurrentVersion()
        {
            if (version >= CurrentVersion)
            {
                return;
            }

            version = CurrentVersion;
            guardPosts = new List<GuardPostSaveEntry>();
            patrolRoutes = new List<PatrolRouteSaveEntry>();
            patrolCursors = new List<PatrolCursorSaveEntry>();
        }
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

        // Absent in old saves, where the initializer below reads as Custom (or Any when every slot is Any).
        public SchedulePreset schedulePreset = SchedulePreset.Custom;

        public float fatigue;

        // Absent in old saves, where the initializer below reads as Suggested.
        public JobPreset lastPreset = JobPreset.Suggested;

        // Absent in old saves, where the initializer below reads as FallBack.
        public AlertResponse alertResponse = AlertResponse.FallBack;
    }

    [Serializable]
    public sealed class GuardPostSaveEntry
    {
        public long id;
        public long jobId;
        public float x;
        public float z;
        public float radius;
        public float facing;
        public int maxWorkers;
    }

    [Serializable]
    public sealed class PatrolRouteSaveEntry
    {
        public long id;
        public long jobId;
        public bool closed;
        public int maxWorkers;
        public float[] xs;
        public float[] zs;
        public float[] dwell;
    }

    [Serializable]
    public sealed class PatrolCursorSaveEntry
    {
        public long jobId;
        public int cursor;
        public int direction;
    }
}
