// Session-wide set of horse ids a save already owns: blocks a stray from spawning twice or returning from the dead.
using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Riding
{
    /// <summary>
    ///     Unity-free known-id set shared by the save provider and the stray spawner. A save row's id is
    ///     restored here before any tile content arrives, or the already-spawned stray with that id is culled
    ///     afterwards. Ids are ordinal, matching the save mapper's de-duplication.
    /// </summary>
    public static class HorseKnownIds
    {
        private static readonly HashSet<string> _ids = new(StringComparer.Ordinal);

        /// <summary>How many non-empty ids the current save knows.</summary>
        public static int Count => _ids.Count;

        /// <summary>Replaces the set with every non-empty id in the rows; a null list clears it.</summary>
        public static void RestoreFromRows(IReadOnlyList<HorseSaveData> rows)
        {
            _ids.Clear();
            if (rows == null) return;

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row == null || string.IsNullOrEmpty(row.id)) continue;

                _ids.Add(row.id);
            }
        }

        /// <summary>Adds one id; false when it was already known or blank.</summary>
        public static bool Add(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;

            return _ids.Add(id);
        }

        /// <summary>True when the current save already contains this horse id.</summary>
        public static bool IsKnown(string id)
        {
            return !string.IsNullOrEmpty(id) && _ids.Contains(id);
        }

        /// <summary>Drops every id; a new session with no save must not inherit the previous one.</summary>
        public static void Clear()
        {
            _ids.Clear();
        }

        /// <summary>Appends the known ids to a caller-owned list, for a save or a probe.</summary>
        public static void CopyTo(List<string> destination)
        {
            if (destination == null) return;

            foreach (var id in _ids) destination.Add(id);
        }

        /// <summary>
        ///     A stray that spawned before the save load must go when its id turns out to be saved. An owned,
        ///     dead or ridden horse is not culled: it is either the saved body itself or in use.
        /// </summary>
        public static bool ShouldCullStray(bool idKnown, bool owned, bool dead, bool ridden)
        {
            return idKnown && !owned && !dead && !ridden;
        }
    }
}
