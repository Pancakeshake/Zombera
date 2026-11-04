// World-level XP anti-farm ledger. One bounded 256-entry ring shared by every
// landscaping job: the falloff multiplier applies per JOB VISIT to a cell, not
// per commit, so a legitimate multi-layer dig pays full and a fresh job on the
// same cell pays the next falloff step. Entries reset after 24 game-hours idle.
using System;

namespace Zombera.Landscaping
{
    [Serializable]
    public struct LandscapeXpLedgerEntry
    {
        public long CellKey;
        public long LastJobId;
        public int JobVisits;
        public float LastGameHour;
        public bool Used;
    }

    public sealed class LandscapeXpLedger
    {
        public const int Capacity = 256;
        public const float ResetGameHours = 24f;

        private readonly LandscapeXpLedgerEntry[] _entries = new LandscapeXpLedgerEntry[Capacity];

        public int UsedCount
        {
            get
            {
                int used = 0;
                for (int i = 0; i < Capacity; i++)
                {
                    if (_entries[i].Used)
                    {
                        used++;
                    }
                }

                return used;
            }
        }

        /// <summary>
        /// Pays movedM3 × falloff(jobVisits - 1), where a visit is one job on the
        /// cell. Repeated commits by the same job do not add a visit.
        /// </summary>
        public float Grant(long cellKey, long jobId, float movedM3, float nowGameHour)
        {
            if (movedM3 <= 0f)
            {
                return 0f;
            }

            int slot = Find(cellKey);
            if (slot < 0)
            {
                slot = FindFree();
                if (slot < 0)
                {
                    slot = FindOldest();
                }

                _entries[slot] = default;
                _entries[slot].CellKey = cellKey;
                _entries[slot].Used = true;
            }

            ref LandscapeXpLedgerEntry entry = ref _entries[slot];
            if (entry.JobVisits > 0 && nowGameHour - entry.LastGameHour >= ResetGameHours)
            {
                entry.JobVisits = 0;
                entry.LastJobId = 0L;
            }

            if (entry.JobVisits == 0 || entry.LastJobId != jobId)
            {
                entry.LastJobId = jobId;
                entry.JobVisits++;
            }

            entry.LastGameHour = nowGameHour;
            return movedM3 * Multiplier(entry.JobVisits);
        }

        public bool Contains(long cellKey)
        {
            return Find(cellKey) >= 0;
        }

        public int GetJobVisits(long cellKey)
        {
            int slot = Find(cellKey);
            return slot < 0 ? 0 : _entries[slot].JobVisits;
        }

        public long GetLastJobId(long cellKey)
        {
            int slot = Find(cellKey);
            return slot < 0 ? 0L : _entries[slot].LastJobId;
        }

        public float GetLastGameHour(long cellKey)
        {
            int slot = Find(cellKey);
            return slot < 0 ? 0f : _entries[slot].LastGameHour;
        }

        public LandscapeXpLedgerEntry GetEntry(int index)
        {
            return _entries[index];
        }

        public void SetEntry(int index, in LandscapeXpLedgerEntry entry)
        {
            _entries[index] = entry;
        }

        public void Clear()
        {
            Array.Clear(_entries, 0, _entries.Length);
        }

        public LandscapeXpLedgerState Capture()
        {
            var state = new LandscapeXpLedgerState
            {
                cellKeys = new long[Capacity],
                lastJobIds = new long[Capacity],
                jobVisits = new int[Capacity],
                lastGameHours = new float[Capacity],
                used = new bool[Capacity],
            };
            for (int i = 0; i < Capacity; i++)
            {
                state.cellKeys[i] = _entries[i].CellKey;
                state.lastJobIds[i] = _entries[i].LastJobId;
                state.jobVisits[i] = _entries[i].JobVisits;
                state.lastGameHours[i] = _entries[i].LastGameHour;
                state.used[i] = _entries[i].Used;
            }

            return state;
        }

        public void Restore(LandscapeXpLedgerState state)
        {
            Clear();
            if (state == null || state.cellKeys == null || state.lastJobIds == null ||
                state.jobVisits == null || state.lastGameHours == null || state.used == null)
            {
                return;
            }

            int count = Capacity;
            count = Math.Min(count, state.cellKeys.Length);
            count = Math.Min(count, state.lastJobIds.Length);
            count = Math.Min(count, state.jobVisits.Length);
            count = Math.Min(count, state.lastGameHours.Length);
            count = Math.Min(count, state.used.Length);
            for (int i = 0; i < count; i++)
            {
                _entries[i] = new LandscapeXpLedgerEntry
                {
                    CellKey = state.cellKeys[i],
                    LastJobId = state.lastJobIds[i],
                    JobVisits = state.jobVisits[i],
                    LastGameHour = state.lastGameHours[i],
                    Used = state.used[i],
                };
            }
        }

        private static float Multiplier(int visits)
        {
            switch (visits)
            {
                case 1:
                    return 1f;
                case 2:
                    return 0.6f;
                case 3:
                    return 0.3f;
                case 4:
                    return 0.1f;
                default:
                    return 0f;
            }
        }

        private int Find(long cellKey)
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (_entries[i].Used && _entries[i].CellKey == cellKey)
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindFree()
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (!_entries[i].Used)
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindOldest()
        {
            int oldest = 0;
            for (int i = 1; i < Capacity; i++)
            {
                if (_entries[i].LastGameHour < _entries[oldest].LastGameHour)
                {
                    oldest = i;
                }
            }

            return oldest;
        }
    }
}
