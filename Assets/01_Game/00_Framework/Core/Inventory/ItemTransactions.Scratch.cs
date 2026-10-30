using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    /// Reusable plan/journal/taken buffers for one TryApply call. A depth-indexed pool gives a
    /// nested TryApply its own scratch object, so it can never clobber an outer call's plan.
    /// </summary>
    internal sealed class ItemTransactionsScratch
    {
        private PlannedLine[] _planned = Array.Empty<PlannedLine>();

        public int UsedLines;
        public readonly List<ItemInstance> Taken = new List<ItemInstance>(4);
        public readonly ItemTransactionJournal Journal = new ItemTransactionJournal();

        public PlannedLine[] EnsurePlanCapacity(int count)
        {
            if (_planned.Length < count)
            {
                Array.Resize(ref _planned, count);
            }

            return _planned;
        }

        public PlannedLine LineAt(int index)
        {
            var line = _planned[index];
            if (line == null)
            {
                line = new PlannedLine();
                _planned[index] = line;
                return line;
            }

            line.Reset();
            return line;
        }

        public void Reset()
        {
            for (var i = 0; i < UsedLines; i++)
            {
                _planned[i].Reset();
            }

            UsedLines = 0;
            Taken.Clear();
            Journal.Reset();
        }
    }

    internal static class ItemTransactionsBuffers
    {
        [ThreadStatic]
        private static ItemTransactionsScratch[] _pool;

        [ThreadStatic]
        private static int _depth;

        public static ItemTransactionsScratch Rent(out int depth)
        {
            depth = _depth;
            _depth++;
            var pool = _pool ??= new ItemTransactionsScratch[4];
            if (depth >= pool.Length)
            {
                Array.Resize(ref pool, depth + 1);
                _pool = pool;
            }

            var scratch = pool[depth] ??= new ItemTransactionsScratch();
            scratch.Reset();
            return scratch;
        }

        public static void Return(ItemTransactionsScratch scratch, int depth)
        {
            scratch.Reset();
            _depth = depth;
        }
    }
}
