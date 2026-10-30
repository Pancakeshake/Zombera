// Save/load clock and cursor fix-ups for WantedSnapshot; pure so the load path is testable offline.
namespace Zombera.Wanted
{
    public static class WantedSnapshotClock
    {
        /// <summary>
        ///     Rebases every absolute timestamp onto the current session clock. Timers are stored as absolute
        ///     "time when this happens" values; after a load the clock restarts, so without this shift a pending
        ///     phone call would complete instantly and every cooldown step would fire on the first tick.
        ///     Values of 0 mean "unused" and stay 0 so a save cannot invent a cooldown or a memory window.
        /// </summary>
        public static void Shift(WantedSnapshot snapshot, float now)
        {
            if (snapshot == null) return;
            float delta = now - snapshot.LastNow;
            snapshot.LastNow = now;

            int perps = SafeCount(snapshot.PerpCount, snapshot.Perpetrators);
            for (int i = 0; i < perps; i++)
            {
                WantedPerpSnapshot perp = snapshot.Perpetrators[i];
                perp.ArrivalAt = ShiftTime(perp.ArrivalAt, delta);
                perp.SearchStart = ShiftTime(perp.SearchStart, delta);
                perp.SearchUntil = ShiftTime(perp.SearchUntil, delta);
                perp.CooldownAt = ShiftTime(perp.CooldownAt, delta);
                perp.WaveAt = ShiftTime(perp.WaveAt, delta);
                perp.MemoryExpiry = ShiftTime(perp.MemoryExpiry, delta);
                snapshot.Perpetrators[i] = perp;
            }

            int groups = SafeCount(snapshot.GroupCount, snapshot.Groups);
            for (int i = 0; i < groups; i++)
            {
                WantedGroupSnapshot group = snapshot.Groups[i];
                group.LastActTime = ShiftTime(group.LastActTime, delta);
                group.GraceUntil = ShiftTime(group.GraceUntil, delta);
                snapshot.Groups[i] = group;
            }

            int reports = SafeCount(snapshot.ReportCount, snapshot.Reports);
            for (int i = 0; i < reports; i++)
            {
                WantedReportSnapshot report = snapshot.Reports[i];
                report.CompleteAt = ShiftTime(report.CompleteAt, delta);
                snapshot.Reports[i] = report;
            }
        }

        /// <summary>
        ///     Lowers a restored ledger cursor when it points past what a restarted ring can hold. The witness
        ///     ledger assigns a fresh sequence range per host instance; carrying a bigger cursor into a new host
        ///     would silently ignore the first records it writes.
        /// </summary>
        public static void ClampCursor(WantedSnapshot snapshot, uint highestConsumed)
        {
            if (snapshot == null) return;
            if (snapshot.Cursor > highestConsumed) snapshot.Cursor = highestConsumed;
        }

        private static float ShiftTime(float value, float delta)
        {
            return value == 0f ? 0f : value + delta;
        }

        private static int SafeCount(int count, WantedPerpSnapshot[] values)
        {
            return Clamp(count, values == null ? 0 : values.Length);
        }

        private static int SafeCount(int count, WantedGroupSnapshot[] values)
        {
            return Clamp(count, values == null ? 0 : values.Length);
        }

        private static int SafeCount(int count, WantedReportSnapshot[] values)
        {
            return Clamp(count, values == null ? 0 : values.Length);
        }

        private static int Clamp(int count, int available)
        {
            if (count < 0) return 0;
            return count > available ? available : count;
        }
    }
}
