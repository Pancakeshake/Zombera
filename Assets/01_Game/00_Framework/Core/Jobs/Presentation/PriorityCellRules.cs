// Pure priority-cell interaction rules: 1-4/Off cycling, Simple mode, and Shift column fill.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs.Presentation
{
    /// <summary>
    ///     What a click on a priority cell does. Every click is a PLAYER edit, so the caller must write with
    ///     <c>MemberJobProfile.SetByPlayer</c> (the PlayerSet bit is what keeps a 1 through a reset).
    /// </summary>
    public static class PriorityCellRules
    {
        public const int Off = 0;
        public const int Lowest = 1;
        public const int Highest = 4;
        public const int SimpleOn = 3;

        /// <summary>Numbers mode: 1 -> 2 -> 3 -> 4 -> Off -> 1 (reverse when <paramref name="forward" /> is false).</summary>
        public static int Next(int stored, bool forward)
        {
            var value = ClampStored(stored);
            if (forward)
            {
                return value >= Highest ? Off : value + 1;
            }

            return value <= Off ? Highest : value - 1;
        }

        /// <summary>Simple mode is a tick: anything on counts as 3, clicking it turns it off.</summary>
        public static int NextSimple(int stored) => ClampStored(stored) == Off ? SimpleOn : Off;

        public static int NextFor(PriorityMode mode, int stored, bool forward) =>
            mode == PriorityMode.Simple ? NextSimple(stored) : Next(stored, forward);

        /// <summary>
        ///     Shift-click: the value every non-leader member's cell in that column receives. This is the
        ///     clicked cell's next value; a fill that yields 1 is still a player set for each member, which is
        ///     why the caller must use the player-write path and never the generator's.
        /// </summary>
        public static int ColumnFillValue(PriorityMode mode, int clickedStored, bool forward) =>
            NextFor(mode, clickedStored, forward);

        /// <summary>
        ///     Applies a column fill, skipping the leader's row. The callback is invoked once per non-leader
        ///     row with the row index, column index and value; the return value is the number of writes.
        /// </summary>
        public static int FillColumn(
            int columnIndex,
            int value,
            IReadOnlyList<bool> isLeader,
            Action<int, int, int> setByPlayer)
        {
            if (columnIndex < 0 || columnIndex >= JobColumns.Count || isLeader == null || setByPlayer == null)
            {
                return 0;
            }

            var writes = 0;
            var clamped = ClampStored(value);
            for (var row = 0; row < isLeader.Count; row++)
            {
                if (isLeader[row])
                {
                    continue;
                }

                setByPlayer(row, columnIndex, clamped);
                writes++;
            }

            return writes;
        }

        public static int ClampStored(int value)
        {
            if (value <= Off)
            {
                return Off;
            }

            return value > Highest ? Highest : value;
        }

        /// <summary>What the chip shows: in Simple mode a stored 2 or 4 is still drawn as 3.</summary>
        public static int DisplayValue(PriorityMode mode, int stored) =>
            mode == PriorityMode.Simple ? (ClampStored(stored) == Off ? Off : SimpleOn) : ClampStored(stored);
    }
}
