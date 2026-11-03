// Scope: the old-save overflow rule. A save can hold more squad rows than the effective cap because the old
// save sweep demoted population survivors. On load only the first max(0, cap - 1) rows are restored (the
// player takes one slot); every later row stays pending unchanged and is written back after the captured
// rows on the next save, so nothing in the save is deleted.
//
// Generic and Unity-free on purpose: PlayerSaveProvider passes SquadMemberSaveData, while the offline NUnit
// project links this file and passes its own row type. Save order is always preserved.
using System;
using System.Collections.Generic;

namespace Zombera.Systems
{
    public static class SquadOverflowRows
    {
        /// <summary>
        ///     Splits rows in save order into the first <paramref name="restoreLimit" /> (restore) and every row
        ///     after it (overflow). A negative limit restores nothing, like a cap of zero. Null entries are not
        ///     rows and are dropped from both sides.
        /// </summary>
        public static (List<T> Restore, List<T> Overflow) Split<T>(IReadOnlyList<T> rows, int restoreLimit)
        {
            var restore = new List<T>();
            var overflow = new List<T>();
            if (rows == null) return (restore, overflow);

            var limit = restoreLimit > 0 ? restoreLimit : 0;
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (ReferenceEquals(row, null)) continue;

                if (restore.Count < limit) restore.Add(row);
                else overflow.Add(row);
            }

            return (restore, overflow);
        }

        /// <summary>
        ///     Captured rows first, then every pending row in its original order. A pending row whose
        ///     <paramref name="idOf" /> matches a captured row's id is skipped, so a row captured live in this
        ///     save is never written twice. Blank ids cannot match, so a blank-id pending row is kept.
        /// </summary>
        public static List<T> MergeForSave<T>(
            IReadOnlyList<T> captured,
            IReadOnlyList<T> pending,
            Func<T, string> idOf)
        {
            var merged = new List<T>();
            var capturedIds = new HashSet<string>(StringComparer.Ordinal);

            if (captured != null)
            {
                for (var i = 0; i < captured.Count; i++)
                {
                    var row = captured[i];
                    if (ReferenceEquals(row, null)) continue;

                    merged.Add(row);
                    var id = GetId(row, idOf);
                    if (!string.IsNullOrWhiteSpace(id)) capturedIds.Add(id);
                }
            }

            if (pending == null) return merged;

            for (var i = 0; i < pending.Count; i++)
            {
                var row = pending[i];
                if (ReferenceEquals(row, null)) continue;

                var id = GetId(row, idOf);
                if (!string.IsNullOrWhiteSpace(id) && capturedIds.Contains(id)) continue;

                merged.Add(row);
            }

            return merged;
        }

        private static string GetId<T>(T row, Func<T, string> idOf)
        {
            return idOf == null ? null : idOf(row);
        }
    }
}
