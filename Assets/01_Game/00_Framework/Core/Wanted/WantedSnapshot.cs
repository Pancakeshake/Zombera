// Save/restore DTO for the whole wanted system; plain public arrays, no Unity types.
using System;

namespace Zombera.Wanted
{
    [Serializable]
    public struct WantedPerpSnapshot
    {
        public long Key;
        public int Heat;
        public int Stars;
        public WantedPhase Phase;
        public float KnownX;
        public float KnownZ;
        public bool HasKnown;
        public float ArrivalAt;
        public int PackageStars;
        public int Cars;
        public int Officers;
        public bool ArmedResponse;
        public int Presence;
        public float SearchStart;
        public float SearchUntil;
        public float CooldownAt;
        public int CooldownEntryStars;
        public float WaveAt;
        public int MemoryStars;
        public float MemoryExpiry;
    }

    [Serializable]
    public struct WantedGroupSnapshot
    {
        public long TargetKey;
        public CrimeKind Crime;
        public long VictimKey;
        public float LastActTime;
        public int ActCount;
        public int StoredActs;
        public int ExtraHeat;
        public int ExtraApplied;
        public bool Reported;
        public bool Closed;
        public bool GraceActive;
        public float GraceUntil;
        public int HouseIdAtOpen;
        public uint[] ActIds;
    }

    [Serializable]
    public struct WantedReportSnapshot
    {
        public uint Sequence;
        public long ObserverKey;
        public long TargetKey;
        public CrimeKind Crime;
        public ReportPath Path;
        public int GroupIndex;
        public float CompleteAt;
        public float CrimeX;
        public float CrimeZ;
        public bool Started;
    }

    public sealed class WantedSnapshot
    {
        public uint Cursor;
        public float LastNow;
        public int LedgerGapRecords;
        public bool GapEventEmitted;
        public int RejectedItems;
        public int PerpCount;
        public int GroupCount;
        public int ReportCount;
        public WantedPerpSnapshot[] Perpetrators;
        public WantedGroupSnapshot[] Groups;
        public WantedReportSnapshot[] Reports;

        public WantedSnapshot() : this(WantedTuning.CreateDefault())
        {
        }

        public WantedSnapshot(WantedTuning tuning)
        {
            WantedTuning source = tuning ?? WantedTuning.CreateDefault();
            int perpCapacity = source.MaxPerpetrators < 0 ? 0 : source.MaxPerpetrators;
            int groupCapacity = source.MaxGroups < 0 ? 0 : source.MaxGroups;
            int reportCapacity = source.MaxPendingReports < 0 ? 0 : source.MaxPendingReports;

            Perpetrators = new WantedPerpSnapshot[perpCapacity];
            Groups = new WantedGroupSnapshot[groupCapacity];
            Reports = new WantedReportSnapshot[reportCapacity];

            for (int i = 0; i < groupCapacity; i++)
            {
                Groups[i].ActIds = new uint[WantedLimits.GroupActs];
            }
        }
    }
}
