// Perpetrator queries, HUD status and pending-report views.
namespace Zombera.Wanted
{
    public sealed partial class WantedSystem
    {
        public int GetStars(long targetKey)
        {
            int index = FindPerpetrator(targetKey);
            return index < 0 ? 0 : _perps[index].Stars;
        }

        public int GetHeat(long targetKey)
        {
            int index = FindPerpetrator(targetKey);
            return index < 0 ? 0 : _perps[index].Heat;
        }

        public WantedPhase GetPhase(long targetKey)
        {
            int index = FindPerpetrator(targetKey);
            return index < 0 ? WantedPhase.Clean : _perps[index].Phase;
        }

        public bool TryGetStatus(long targetKey, out WantedStatus status)
        {
            status = default(WantedStatus);
            int index = FindPerpetrator(targetKey);
            if (index < 0) return false;

            ref PerpetratorState perp = ref _perps[index];
            status.Stars = perp.Stars;
            status.Heat = perp.Heat;
            status.Phase = perp.Phase;
            status.Presence = perp.Presence;
            status.HousesAllowed = SearchModel.HousesAllowed(perp.Stars, _tuning);
            status.SearchAnchorX = perp.KnownX;
            status.SearchAnchorZ = perp.KnownZ;
            status.PendingReports = CountPendingFor(targetKey);

            if (perp.Phase == WantedPhase.Responding)
            {
                status.ArrivalRemaining = Remaining(perp.ArrivalAt);
            }
            if (perp.Phase == WantedPhase.Searching)
            {
                status.SearchRemaining = Remaining(perp.SearchUntil);
                float elapsed = _now - perp.SearchStart;
                status.SearchRadius = SearchModel.Radius(elapsed, _tuning);
            }
            if (perp.Phase == WantedPhase.Cooldown)
            {
                status.CooldownRemaining = Remaining(perp.CooldownAt);
            }
            if (perp.MemoryStars > 0)
            {
                status.MemoryStars = perp.MemoryStars;
                status.MemoryRemaining = Remaining(perp.MemoryExpiry);
            }
            return true;
        }

        public int SquadMaxStars(long[] keys, int count)
        {
            if (keys == null || count <= 0) return 0;
            if (count > keys.Length) count = keys.Length;
            int max = 0;
            for (int i = 0; i < count; i++)
            {
                int stars = GetStars(keys[i]);
                if (stars > max) max = stars;
            }
            return max;
        }

        public int PendingReportsFor(long targetKey, ReportView[] dest)
        {
            if (dest == null) return 0;
            int written = 0;
            for (int i = 0; i < _reportCount && written < dest.Length; i++)
            {
                if (!_reports[i].Started || _reports[i].TargetKey != targetKey) continue;
                dest[written].ObserverKey = _reports[i].ObserverKey;
                dest[written].Path = _reports[i].Path;
                dest[written].Crime = _reports[i].Crime;
                dest[written].Remaining = Remaining(_reports[i].CompleteAt);
                written++;
            }
            return written;
        }

        private int CountPendingFor(long targetKey)
        {
            int count = 0;
            for (int i = 0; i < _reportCount; i++)
            {
                if (_reports[i].TargetKey == targetKey) count++;
            }
            return count;
        }

        private float Remaining(float at)
        {
            float remaining = at - _now;
            return remaining < 0f ? 0f : remaining;
        }
    }
}
