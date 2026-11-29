using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    internal sealed class PlannedLine
    {
        public ItemTransactionLine Line;
        public readonly List<PlannedChunk> Chunks = new List<PlannedChunk>();

        public void Reset()
        {
            Line = default;
            Chunks.Clear();
        }
    }

    internal struct PlannedChunk
    {
        public long InstanceId;
        public int Quantity;
        public string DefId;
        public byte Quality;
        public long SourceStolen;
    }

    internal static class ItemTransactionsPlan
    {
        private const string CashDefId = "currency_cash";

        public static bool PlanAll(
            in ItemTransaction transaction,
            ItemTransactionsScratch scratch,
            out PlannedLine[] planned,
            out int plannedCount,
            out ItemTransactionResult result,
            out int failedLineIndex)
        {
            var lines = transaction.Lines;
            planned = scratch.EnsurePlanCapacity(lines.Count);
            plannedCount = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                var plannedLine = scratch.LineAt(i);
                scratch.UsedLines = i + 1;
                var lineResult = PlanLine(lines[i], plannedLine);
                if (lineResult != ItemTransactionResult.Ok)
                {
                    result = lineResult;
                    failedLineIndex = i;
                    return false;
                }

                plannedCount = i + 1;
            }

            result = ItemTransactionResult.Ok;
            failedLineIndex = -1;
            return true;
        }

        public static long EffectiveStolen(string defId, long sourceStolen, long markStolenFrom)
        {
            if (string.Equals(defId, CashDefId, StringComparison.Ordinal))
            {
                return 0L;
            }

            return markStolenFrom != 0L ? markStolenFrom : sourceStolen;
        }

        private static ItemTransactionResult PlanLine(
            ItemTransactionLine line,
            PlannedLine plannedLine)
        {
            if (line.From == null || line.To == null ||
                ReferenceEquals(line.From, line.To) ||
                line.Quantity <= 0)
            {
                return ItemTransactionResult.InvalidLine;
            }

            plannedLine.Line = line;
            plannedLine.Chunks.Clear();
            if (line.InstanceId != 0L)
            {
                if (!TryFindInstance(line.From, line.InstanceId, out var item))
                {
                    return ItemTransactionResult.InvalidLine;
                }

                var result = PlanOne(item, line.Quantity, plannedLine);
                if (result != ItemTransactionResult.Ok)
                {
                    return result;
                }
            }
            else
            {
                var result = PlanMany(line, plannedLine);
                if (result != ItemTransactionResult.Ok)
                {
                    return result;
                }
            }

            if (plannedLine.Chunks.Count == 0)
            {
                return ItemTransactionResult.InsufficientSource;
            }

            var first = plannedLine.Chunks[0];
            var stolen = EffectiveStolen(first.DefId, first.SourceStolen, line.MarkStolenFrom);
            var targetKey = new ItemStackKey(first.DefId, first.Quality, stolen);
            var canAdd = line.To is ItemContainer container
                ? container.CanAddCore(targetKey, line.Quantity, out _, plannedLine.Chunks.Count)
                : line.To.CanAdd(targetKey, line.Quantity);
            if (!canAdd)
            {
                return ItemTransactionResult.TargetFull;
            }

            return ItemTransactionResult.Ok;
        }

        private static ItemTransactionResult PlanOne(
            ItemInstance item,
            int quantity,
            PlannedLine planned)
        {
            var visible = VisibleOf(planned.Line.From, item);
            if (visible < quantity)
            {
                return item.Quantity >= quantity
                    ? ItemTransactionResult.Reserved
                    : ItemTransactionResult.InsufficientSource;
            }

            planned.Chunks.Add(new PlannedChunk
            {
                InstanceId = item.InstanceId,
                Quantity = quantity,
                DefId = item.DefId,
                Quality = (byte)item.Quality,
                SourceStolen = item.StolenFromOwnerKey
            });
            return ItemTransactionResult.Ok;
        }

        private static ItemTransactionResult PlanMany(
            ItemTransactionLine line,
            PlannedLine planned)
        {
            var remaining = line.Quantity;
            var total = 0;
            var contents = line.From.Contents;
            if (contents == null)
            {
                return ItemTransactionResult.InsufficientSource;
            }

            for (var i = 0; i < contents.Count && remaining > 0; i++)
            {
                var item = contents[i];
                if (!MatchesLine(item, line))
                {
                    continue;
                }

                total += item.Quantity;
                var visible = VisibleOf(line.From, item);
                if (visible <= 0)
                {
                    continue;
                }

                var take = Math.Min(visible, remaining);
                planned.Chunks.Add(new PlannedChunk
                {
                    InstanceId = item.InstanceId,
                    Quantity = take,
                    DefId = item.DefId,
                    Quality = (byte)item.Quality,
                    SourceStolen = item.StolenFromOwnerKey
                });
                remaining -= take;
            }

            if (remaining > 0)
            {
                return total >= line.Quantity
                    ? ItemTransactionResult.Reserved
                    : ItemTransactionResult.InsufficientSource;
            }

            return ItemTransactionResult.Ok;
        }

        private static bool MatchesLine(ItemInstance item, ItemTransactionLine line)
        {
            if (!string.Equals(item.DefId, line.Key.DefId, StringComparison.Ordinal))
            {
                return false;
            }

            if (line.MatchAnyKey)
            {
                return true;
            }

            return (byte)item.Quality == line.Key.Quality &&
                   item.StolenFromOwnerKey == line.Key.StolenFromOwnerKey;
        }

        private static bool TryFindInstance(IItemStore store, long instanceId, out ItemInstance item)
        {
            var contents = store.Contents;
            if (contents != null)
            {
                for (var i = 0; i < contents.Count; i++)
                {
                    if (contents[i].InstanceId == instanceId)
                    {
                        item = contents[i];
                        return true;
                    }
                }
            }

            item = null;
            return false;
        }

        private static int VisibleOf(IItemStore store, ItemInstance item)
        {
            if (store is ItemContainer container)
            {
                return container.VisibleQuantity(item);
            }

            return item.Quantity;
        }
    }
}
