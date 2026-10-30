// Whole-system capture/restore; arrays are reused so a tick never allocates.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        public void Capture(WantedSnapshot dest)
        {
            if (dest == null) return;
            EnsureSnapshotCapacity(dest);

            dest.Cursor = _cursor;
            dest.LastNow = _now;
            dest.LedgerGapRecords = _ledgerGapRecords;
            dest.GapEventEmitted = _gapEventEmitted;
            dest.RejectedItems = _rejectedItems;
            dest.PerpCount = _perpCount;
            dest.GroupCount = _groupCount;
            dest.ReportCount = _reportCount;

            for (int i = 0; i < _perpCount; i++) CapturePerpetrator(dest, i);
            for (int i = 0; i < _groupCount; i++) CaptureGroup(dest, i);
            for (int i = 0; i < _reportCount; i++) CaptureReport(dest, i);
        }

        public void Restore(WantedSnapshot src)
        {
            if (src == null)
            {
                ResetAll();
                return;
            }

            int perpAvailable = src.Perpetrators == null ? 0 : src.Perpetrators.Length;
            int groupAvailable = src.Groups == null ? 0 : src.Groups.Length;
            int reportAvailable = src.Reports == null ? 0 : src.Reports.Length;
            int perpCount = SafeCount(src.PerpCount, _perps.Length, perpAvailable);
            int groupCount = SafeCount(src.GroupCount, _groups.Length, groupAvailable);
            int reportCount = SafeCount(src.ReportCount, _reports.Length, reportAvailable);

            _perpCount = perpCount;
            _groupCount = groupCount;
            _reportCount = reportCount;
            _cursor = src.Cursor;
            _now = src.LastNow;
            _ledgerGapRecords = src.LedgerGapRecords;
            _gapEventEmitted = src.GapEventEmitted;
            _rejectedItems = src.RejectedItems;
            _eventHead = 0;
            _eventCount = 0;

            for (int i = 0; i < perpCount; i++) RestorePerpetrator(src, i);
            for (int i = 0; i < groupCount; i++) RestoreGroup(src, i);
            for (int i = 0; i < reportCount; i++) RestoreReport(src, i);
        }

        private void EnsureSnapshotCapacity(WantedSnapshot dest)
        {
            if (dest.Perpetrators == null || dest.Perpetrators.Length < _perps.Length)
            {
                dest.Perpetrators = new WantedPerpSnapshot[_perps.Length];
            }
            if (dest.Groups == null || dest.Groups.Length < _groups.Length)
            {
                dest.Groups = new WantedGroupSnapshot[_groups.Length];
            }
            if (dest.Reports == null || dest.Reports.Length < _reports.Length)
            {
                dest.Reports = new WantedReportSnapshot[_reports.Length];
            }
        }

        private void CapturePerpetrator(WantedSnapshot dest, int index)
        {
            ref PerpetratorState perp = ref _perps[index];
            ref WantedPerpSnapshot snap = ref dest.Perpetrators[index];
            snap.Key = perp.Key;
            snap.Heat = perp.Heat;
            snap.Stars = perp.Stars;
            snap.Phase = perp.Phase;
            snap.KnownX = perp.KnownX;
            snap.KnownZ = perp.KnownZ;
            snap.HasKnown = perp.HasKnown;
            snap.ArrivalAt = perp.ArrivalAt;
            snap.PackageStars = perp.PackageStars;
            snap.Cars = perp.Cars;
            snap.Officers = perp.Officers;
            snap.ArmedResponse = perp.ArmedResponse;
            snap.Presence = (int)perp.Presence;
            snap.SearchStart = perp.SearchStart;
            snap.SearchUntil = perp.SearchUntil;
            snap.CooldownAt = perp.CooldownAt;
            snap.CooldownEntryStars = perp.CooldownEntryStars;
            snap.WaveAt = perp.WaveAt;
            snap.MemoryStars = perp.MemoryStars;
            snap.MemoryExpiry = perp.MemoryExpiry;
        }

        private void CaptureGroup(WantedSnapshot dest, int index)
        {
            ref CrimeGroup group = ref _groups[index];
            ref WantedGroupSnapshot snap = ref dest.Groups[index];
            snap.TargetKey = group.TargetKey;
            snap.Crime = group.Crime;
            snap.VictimKey = group.VictimKey;
            snap.LastActTime = group.LastActTime;
            snap.ActCount = group.ActCount;
            snap.StoredActs = group.StoredActs;
            snap.ExtraHeat = group.ExtraHeat;
            snap.ExtraApplied = group.ExtraApplied;
            snap.Reported = group.Reported;
            snap.Closed = group.Closed;
            snap.GraceActive = group.GraceActive;
            snap.GraceUntil = group.GraceUntil;
            snap.HouseIdAtOpen = group.HouseIdAtOpen;
            if (snap.ActIds == null) snap.ActIds = new uint[WantedLimits.GroupActs];

            uint[] source = _groupActIds[index];
            int stored = group.StoredActs < snap.ActIds.Length ? group.StoredActs : snap.ActIds.Length;
            for (int i = 0; i < stored; i++) snap.ActIds[i] = source[i];
        }

        private void CaptureReport(WantedSnapshot dest, int index)
        {
            ref PendingReport report = ref _reports[index];
            ref WantedReportSnapshot snap = ref dest.Reports[index];
            snap.Sequence = report.Sequence;
            snap.ObserverKey = report.ObserverKey;
            snap.TargetKey = report.TargetKey;
            snap.Crime = report.Crime;
            snap.Path = report.Path;
            snap.GroupIndex = report.GroupIndex;
            snap.CompleteAt = report.CompleteAt;
            snap.CrimeX = report.CrimeX;
            snap.CrimeZ = report.CrimeZ;
            snap.Started = report.Started;
        }

        private void RestorePerpetrator(WantedSnapshot src, int index)
        {
            WantedPerpSnapshot snap = src.Perpetrators[index];
            ref PerpetratorState perp = ref _perps[index];
            perp.Key = snap.Key;
            perp.Heat = snap.Heat;
            perp.Stars = snap.Stars;
            perp.Phase = snap.Phase;
            perp.KnownX = snap.KnownX;
            perp.KnownZ = snap.KnownZ;
            perp.HasKnown = snap.HasKnown;
            perp.ArrivalAt = snap.ArrivalAt;
            perp.PackageStars = snap.PackageStars;
            perp.Cars = snap.Cars;
            perp.Officers = snap.Officers;
            perp.ArmedResponse = snap.ArmedResponse;
            perp.Presence = (PolicePresence)snap.Presence;
            perp.SearchStart = snap.SearchStart;
            perp.SearchUntil = snap.SearchUntil;
            perp.CooldownAt = snap.CooldownAt;
            perp.CooldownEntryStars = snap.CooldownEntryStars;
            perp.WaveAt = snap.WaveAt;
            perp.MemoryStars = snap.MemoryStars;
            perp.MemoryExpiry = snap.MemoryExpiry;
        }

        private void RestoreGroup(WantedSnapshot src, int index)
        {
            WantedGroupSnapshot snap = src.Groups[index];
            ref CrimeGroup group = ref _groups[index];
            group.TargetKey = snap.TargetKey;
            group.Crime = snap.Crime;
            group.VictimKey = snap.VictimKey;
            group.LastActTime = snap.LastActTime;
            group.ActCount = snap.ActCount;
            group.ExtraHeat = snap.ExtraHeat;
            group.ExtraApplied = snap.ExtraApplied;
            group.Reported = snap.Reported;
            group.Closed = snap.Closed;
            group.GraceActive = snap.GraceActive;
            group.GraceUntil = snap.GraceUntil;
            group.HouseIdAtOpen = snap.HouseIdAtOpen;

            uint[] dest = _groupActIds[index];
            int stored = snap.StoredActs;
            if (snap.ActIds != null && stored > snap.ActIds.Length) stored = snap.ActIds.Length;
            if (stored > dest.Length) stored = dest.Length;
            if (snap.ActIds == null) stored = 0;
            for (int i = 0; i < stored; i++) dest[i] = snap.ActIds[i];
            group.StoredActs = stored;
        }

        private void RestoreReport(WantedSnapshot src, int index)
        {
            WantedReportSnapshot snap = src.Reports[index];
            ref PendingReport report = ref _reports[index];
            report.Sequence = snap.Sequence;
            report.ObserverKey = snap.ObserverKey;
            report.TargetKey = snap.TargetKey;
            report.Crime = snap.Crime;
            report.Path = snap.Path;
            report.CompleteAt = snap.CompleteAt;
            report.CrimeX = snap.CrimeX;
            report.CrimeZ = snap.CrimeZ;
            report.Started = snap.Started;
            report.GroupIndex = snap.GroupIndex >= 0 && snap.GroupIndex < _groupCount ? snap.GroupIndex : -1;
        }

        private static int SafeCount(int requested, int capacity, int available)
        {
            if (requested < 0) return 0;
            if (requested > capacity) requested = capacity;
            return requested > available ? available : requested;
        }
    }
}
