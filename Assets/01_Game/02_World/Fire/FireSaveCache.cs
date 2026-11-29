// Scope: F1a world fire - the load-time hand-off between the save provider and live fire sources.
using System;
using System.Collections.Generic;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Static staging area filled by <see cref="FireSaveProvider" /> during load. Structure fires take
    ///     their record from here in OnEnable (the tile stream decides when a root exists); the director
    ///     takes every free-standing record on its first tick after the load.
    /// </summary>
    public static class FireSaveCache
    {
        private static readonly List<FireSaveRecord> Records = new(32);
        private static int _generation;

        public static int Count => Records.Count;

        /// <summary>Increments on every load (or clear), so the director spawns free records once per load.</summary>
        public static int Generation => _generation;

        /// <summary>Spread state decoded with the last load; default until a save with fires is loaded.</summary>
        public static FireSpreadState Spread { get; private set; }

        public static void Clear()
        {
            Records.Clear();
            Spread = default;
            _generation++;
        }

        public static void Set(IReadOnlyList<FireSaveRecord> records, FireSpreadState spread)
        {
            Set(records);
            Spread = spread;
        }

        public static void Set(IReadOnlyList<FireSaveRecord> records)
        {
            Clear();
            if (records == null) return;

            for (var i = 0; i < records.Count; i++) Records.Add(records[i]);
        }

        /// <summary>
        ///     Stages one record, replacing any structure record with the same id. Fires that stream out
        ///     call this from OnDisable so a rebuilt structure root can take the record back on stream-in.
        /// </summary>
        public static void Put(in FireSaveRecord record)
        {
            if (record.Kind == FireSaveKind.Structure && !string.IsNullOrEmpty(record.StructureId))
            {
                for (var i = 0; i < Records.Count; i++)
                {
                    if (Records[i].Kind != FireSaveKind.Structure) continue;
                    if (!string.Equals(Records[i].StructureId, record.StructureId, StringComparison.Ordinal)) continue;

                    Records[i] = record;
                    return;
                }
            }

            Records.Add(record);
        }

        /// <summary>
        ///     Appends the cached structure records, skipping ids already present in <paramref name="into" />
        ///     so a live source always wins over a stashed record for the same structure.
        /// </summary>
        public static void CopyStructureRecords(List<FireSaveRecord> into)
        {
            if (into == null) return;

            for (var i = 0; i < Records.Count; i++)
            {
                var record = Records[i];
                if (record.Kind != FireSaveKind.Structure) continue;
                if (ContainsStructureId(into, record.StructureId)) continue;

                into.Add(record);
            }
        }

        private static bool ContainsStructureId(List<FireSaveRecord> records, string structureId)
        {
            for (var i = 0; i < records.Count; i++)
            {
                if (records[i].Kind != FireSaveKind.Structure) continue;
                if (string.Equals(records[i].StructureId, structureId, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        /// <summary>Drops the structure record with this id. Used when the structure is demolished.</summary>
        public static bool Remove(string persistKey)
        {
            if (string.IsNullOrEmpty(persistKey)) return false;

            for (var i = 0; i < Records.Count; i++)
            {
                if (Records[i].Kind != FireSaveKind.Structure) continue;
                if (!string.Equals(Records[i].StructureId, persistKey, StringComparison.Ordinal)) continue;

                Records.RemoveAt(i);
                return true;
            }

            return false;
        }

        /// <summary>Takes the structure record with this id, or returns false when none was saved.</summary>
        public static bool TryTake(string persistKey, out FireSaveRecord record)
        {
            record = default;
            if (string.IsNullOrEmpty(persistKey)) return false;

            for (var i = 0; i < Records.Count; i++)
            {
                if (Records[i].Kind != FireSaveKind.Structure) continue;
                if (!string.Equals(Records[i].StructureId, persistKey, StringComparison.Ordinal)) continue;

                record = Records[i];
                Records.RemoveAt(i);
                return true;
            }

            return false;
        }

        /// <summary>Moves every free-standing record into <paramref name="into" /> and returns the count.</summary>
        internal static int TakeFreeStanding(List<FireSaveRecord> into)
        {
            if (into == null) return 0;

            var taken = 0;
            for (var i = 0; i < Records.Count; i++)
            {
                if (Records[i].Kind != FireSaveKind.FreeStanding) continue;

                into.Add(Records[i]);
                Records.RemoveAt(i);
                i--;
                taken++;
            }

            return taken;
        }
    }
}
