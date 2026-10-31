// Serializable save payload for the wanted system. WantedSnapshot itself is a plain runtime class (not
// [Serializable]), so this DTO carries the same fields and rebuilds a snapshot on load. Perpetrator keys are
// already save-stable (WantedKeys): the player is a constant and every other unit hashes its persistent
// Unit.UnitId, so no key remap table is needed here.
using System;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    [Serializable]
    public sealed class WantedSaveData
    {
        // Mirrors WantedLimits.GroupActs in the pure core; each group's act ids are flattened below because a
        // jagged array inside an array of structs is not a shape Unity's JsonUtility serialises reliably.
        public const int ActIdsPerGroup = 32;

        public bool hasData;
        public int sessionId;
        public int worldGeneration;
        public int perceptionHostInstanceId;
        public uint cursor;
        public float lastNow;
        public int ledgerGapRecords;
        public bool gapEventEmitted;
        public int rejectedItems;
        public int perpCount;
        public int groupCount;
        public int reportCount;
        public WantedPerpSnapshot[] perpetrators = Array.Empty<WantedPerpSnapshot>();
        public WantedGroupSnapshot[] groups = Array.Empty<WantedGroupSnapshot>();
        public WantedReportSnapshot[] reports = Array.Empty<WantedReportSnapshot>();
        public uint[] groupActIds = Array.Empty<uint>();

        // Every long key is mirrored as a low/high int pair and written back in ToSnapshot. Unity 6 does
        // persist 64-bit integers, but a silent serializer change would lose exactly the save-stable keys
        // this feature exists for, so the file format does not depend on it. The long fields inside the
        // snapshot structs stay authoritative at runtime; these arrays only exist for the file.
        public int[] perpKeyLow = Array.Empty<int>();
        public int[] perpKeyHigh = Array.Empty<int>();
        public int[] groupTargetLow = Array.Empty<int>();
        public int[] groupTargetHigh = Array.Empty<int>();
        public int[] groupVictimLow = Array.Empty<int>();
        public int[] groupVictimHigh = Array.Empty<int>();
        public int[] reportObserverLow = Array.Empty<int>();
        public int[] reportObserverHigh = Array.Empty<int>();
        public int[] reportTargetLow = Array.Empty<int>();
        public int[] reportTargetHigh = Array.Empty<int>();

        public void ReadFrom(WantedSnapshot source, int hostInstanceId, int session, int generation)
        {
            hasData = source != null;
            perceptionHostInstanceId = hostInstanceId;
            sessionId = session;
            worldGeneration = generation;
            if (source == null) return;

            cursor = source.Cursor;
            lastNow = source.LastNow;
            ledgerGapRecords = source.LedgerGapRecords;
            gapEventEmitted = source.GapEventEmitted;
            rejectedItems = source.RejectedItems;
            perpCount = source.PerpCount;
            groupCount = source.GroupCount;
            reportCount = source.ReportCount;

            perpetrators = Copy(source.Perpetrators, source.PerpCount);
            reports = Copy(source.Reports, source.ReportCount);
            groups = Copy(source.Groups, source.GroupCount);
            PackKeys(source);
            FlattenGroupActs(source);
            // The flat groupActIds array above is the authoritative copy; dropping the per-group jagged
            // array keeps the serialized payload free of nested arrays JsonUtility may refuse.
            for (int i = 0; i < groups.Length; i++) groups[i].ActIds = null;
        }

        public WantedSnapshot ToSnapshot(WantedTuning tuning)
        {
            var snapshot = new WantedSnapshot(tuning)
            {
                Cursor = cursor,
                LastNow = lastNow,
                LedgerGapRecords = ledgerGapRecords,
                GapEventEmitted = gapEventEmitted,
                RejectedItems = rejectedItems,
                PerpCount = perpCount,
                GroupCount = groupCount,
                ReportCount = reportCount
            };

            if (perpetrators != null && perpetrators.Length > 0) snapshot.Perpetrators = perpetrators;
            if (reports != null && reports.Length > 0) snapshot.Reports = reports;
            UnpackKeys();
            if (groups == null || groups.Length == 0) return snapshot;

            for (int i = 0; i < groups.Length; i++)
            {
                WantedGroupSnapshot group = groups[i];
                group.ActIds = RebuildActs(i, group.StoredActs);
                groups[i] = group;
            }
            snapshot.Groups = groups;
            return snapshot;
        }

        private void PackKeys(WantedSnapshot source)
        {
            perpKeyLow = new int[perpCount];
            perpKeyHigh = new int[perpCount];
            for (int i = 0; i < perpCount; i++) Split(source.Perpetrators[i].Key, perpKeyLow, perpKeyHigh, i);

            groupTargetLow = new int[groupCount];
            groupTargetHigh = new int[groupCount];
            groupVictimLow = new int[groupCount];
            groupVictimHigh = new int[groupCount];
            for (int i = 0; i < groupCount; i++)
            {
                Split(source.Groups[i].TargetKey, groupTargetLow, groupTargetHigh, i);
                Split(source.Groups[i].VictimKey, groupVictimLow, groupVictimHigh, i);
            }

            reportObserverLow = new int[reportCount];
            reportObserverHigh = new int[reportCount];
            reportTargetLow = new int[reportCount];
            reportTargetHigh = new int[reportCount];
            for (int i = 0; i < reportCount; i++)
            {
                Split(source.Reports[i].ObserverKey, reportObserverLow, reportObserverHigh, i);
                Split(source.Reports[i].TargetKey, reportTargetLow, reportTargetHigh, i);
            }
        }

        private void UnpackKeys()
        {
            if (perpetrators != null)
            {
                for (int i = 0; i < perpetrators.Length; i++)
                {
                    WantedPerpSnapshot perp = perpetrators[i];
                    perp.Key = Join(perpKeyLow, perpKeyHigh, i);
                    perpetrators[i] = perp;
                }
            }
            if (groups != null)
            {
                for (int i = 0; i < groups.Length; i++)
                {
                    WantedGroupSnapshot group = groups[i];
                    group.TargetKey = Join(groupTargetLow, groupTargetHigh, i);
                    group.VictimKey = Join(groupVictimLow, groupVictimHigh, i);
                    groups[i] = group;
                }
            }
            if (reports != null)
            {
                for (int i = 0; i < reports.Length; i++)
                {
                    WantedReportSnapshot report = reports[i];
                    report.ObserverKey = Join(reportObserverLow, reportObserverHigh, i);
                    report.TargetKey = Join(reportTargetLow, reportTargetHigh, i);
                    reports[i] = report;
                }
            }
        }

        private static void Split(long value, int[] low, int[] high, int index)
        {
            low[index] = unchecked((int)value);
            high[index] = unchecked((int)(value >> 32));
        }

        private static long Join(int[] low, int[] high, int index)
        {
            if (low == null || high == null || index >= low.Length || index >= high.Length) return 0L;
            uint lowBits = unchecked((uint)low[index]);
            return ((long)high[index] << 32) | lowBits;
        }

        private void FlattenGroupActs(WantedSnapshot source)
        {
            int count = source.Groups == null ? 0 : source.GroupCount;
            groupActIds = new uint[count * ActIdsPerGroup];
            for (int i = 0; i < count; i++)
            {
                uint[] acts = source.Groups[i].ActIds;
                int stored = source.Groups[i].StoredActs;
                if (acts == null) stored = 0;
                if (stored > acts?.Length) stored = acts.Length;
                if (stored > ActIdsPerGroup) stored = ActIdsPerGroup;
                for (int j = 0; j < stored; j++) groupActIds[i * ActIdsPerGroup + j] = acts[j];
            }
        }

        private uint[] RebuildActs(int groupIndex, int stored)
        {
            var acts = new uint[ActIdsPerGroup];
            if (stored > ActIdsPerGroup) stored = ActIdsPerGroup;
            int offset = groupIndex * ActIdsPerGroup;
            for (int j = 0; j < stored; j++)
            {
                if (groupActIds != null && offset + j < groupActIds.Length) acts[j] = groupActIds[offset + j];
            }
            return acts;
        }

        private static T[] Copy<T>(T[] source, int count)
        {
            if (source == null || count <= 0) return Array.Empty<T>();
            if (count > source.Length) count = source.Length;
            var copy = new T[count];
            Array.Copy(source, copy, count);
            return copy;
        }
    }
}
