using System.Collections.Generic;

namespace Zombera.Inventory
{
    public static class ItemTransactions
    {
        public static ItemTransactionResult TryApply(in ItemTransaction tx)
        {
            return TryApply(in tx, out _);
        }

        public static ItemTransactionResult TryApply(
            in ItemTransaction tx,
            out int failedLineIndex)
        {
            failedLineIndex = -1;
            if (tx == null || tx.Lines.Count == 0)
            {
                return ItemTransactionResult.Ok;
            }

            var scratch = ItemTransactionsBuffers.Rent(out var depth);
            try
            {
                if (!ItemTransactionsPlan.PlanAll(
                        in tx,
                        scratch,
                        out var planned,
                        out var plannedCount,
                        out var planResult,
                        out failedLineIndex))
                {
                    return planResult;
                }

                for (var i = 0; i < plannedCount; i++)
                {
                    var result = ApplyLine(planned[i], scratch.Journal, scratch.Taken);
                    if (result != ItemTransactionResult.Ok)
                    {
                        scratch.Journal.Rewind();
                        failedLineIndex = i;
                        return result;
                    }
                }

                failedLineIndex = -1;
                return ItemTransactionResult.Ok;
            }
            finally
            {
                ItemTransactionsBuffers.Return(scratch, depth);
            }
        }

        private static ItemTransactionResult ApplyLine(
            PlannedLine planned,
            ItemTransactionJournal journal,
            List<ItemInstance> taken)
        {
            var line = planned.Line;
            for (var i = 0; i < planned.Chunks.Count; i++)
            {
                var chunk = planned.Chunks[i];
                taken.Clear();
                journal.Snapshot(line.From);
                if (!line.From.TryRemoveInstance(chunk.InstanceId, chunk.Quantity, taken) ||
                    taken.Count != 1)
                {
                    return ItemTransactionResult.InvalidLine;
                }

                var instance = taken[0];
                instance.StolenFromOwnerKey = ItemTransactionsPlan.EffectiveStolen(
                    chunk.DefId,
                    chunk.SourceStolen,
                    line.MarkStolenFrom);
                journal.Snapshot(line.To);
                if (!line.To.CanAdd(instance, instance.Quantity))
                {
                    return ItemTransactionResult.TargetFull;
                }

                if (!line.To.TryAdd(instance, out _))
                {
                    return ItemTransactionResult.InvalidLine;
                }
            }

            return ItemTransactionResult.Ok;
        }
    }
}
