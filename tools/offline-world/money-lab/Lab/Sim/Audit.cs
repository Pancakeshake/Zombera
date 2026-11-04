// G3 audit: daily cash conservation, no negative wallet line, and failed transactions leave stores unchanged.
using System;
using System.Collections.Generic;
using System.Text;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.MoneyLab
{
    public sealed class CashAudit
    {
        private readonly List<NpcWallet> _wallets = new List<NpcWallet>();
        private readonly IItemStore _player;
        private readonly IItemStore _sink;

        private long _dayStartTotal;
        private long _expectedTotal;
        private long _expectedDayRegen;

        public CashAudit(List<NpcAgent> agents, IItemStore player, IItemStore sink)
        {
            for (int i = 0; i < agents.Count; i++)
            {
                _wallets.Add(agents[i].Wallet);
            }

            _player = player;
            _sink = sink;
        }

        public int ConservationViolations { get; private set; }
        public int NegativeViolations { get; private set; }
        public int RollbackViolations { get; private set; }
        public int RestockFormulaViolations { get; private set; }
        public int OkApplications { get; private set; }
        public int FailedApplications { get; private set; }
        public long RestockRegen { get; private set; }
        public string FirstViolation { get; private set; }

        public void BeginDay()
        {
            _dayStartTotal = TotalCash();
            _expectedDayRegen = 0;
        }

        public void ExpectCashRegen(long amount)
        {
            _expectedDayRegen += amount;
        }

        public void AfterRestock()
        {
            _expectedTotal = TotalCash();
            long observed = _expectedTotal - _dayStartTotal;
            if (observed != _expectedDayRegen)
            {
                RestockFormulaViolations++;
                Note("restock regen observed " + observed + " != expected " + _expectedDayRegen);
            }

            RestockRegen += observed;
        }

        public void EndDay(int day)
        {
            CheckNoNegative(day);
            long end = TotalCash();
            if (end != _expectedTotal)
            {
                ConservationViolations++;
                Note("day " + day + " conservation: cash " + end + " != expected " + _expectedTotal);
            }
        }

        public ItemTransactionResult Apply(ItemTransaction tx, IItemStore first, IItemStore second)
        {
            string before = Snapshot(first) + "|" + Snapshot(second);
            ItemTransactionResult result = ItemTransactions.TryApply(in tx);
            if (result == ItemTransactionResult.Ok)
            {
                OkApplications++;
            }
            else
            {
                FailedApplications++;
                if (!string.Equals(before, Snapshot(first) + "|" + Snapshot(second), StringComparison.Ordinal))
                {
                    RollbackViolations++;
                    Note("rollback changed a store after " + result);
                }
            }

            return result;
        }

        public TradeCommitResult Commit(
            TradeTransaction transaction,
            TradeCommitRequest request,
            IItemStore player,
            NpcWallet wallet)
        {
            string before = Snapshot(player) + "|" + Snapshot(wallet);
            TradeCommitResult result = transaction.TryCommit(request);
            if (result.Ok)
            {
                OkApplications++;
            }
            else
            {
                FailedApplications++;
                if (!string.Equals(before, Snapshot(player) + "|" + Snapshot(wallet), StringComparison.Ordinal))
                {
                    RollbackViolations++;
                    Note("rollback changed a store after " + result.Refusal);
                }
            }

            return result;
        }

        public void NoteExternalMove(bool moved, string before, IItemStore first, IItemStore second)
        {
            if (moved)
            {
                OkApplications++;
                return;
            }

            if (!string.Equals(before, Snapshot(first) + "|" + Snapshot(second), StringComparison.Ordinal))
            {
                FailedApplications++;
                RollbackViolations++;
                Note("external apply changed a store without moving a line");
            }
        }

        public long TotalCash()
        {
            long total = _player.Count(EconomyIds.CurrencyCash) + _sink.Count(EconomyIds.CurrencyCash);
            for (int i = 0; i < _wallets.Count; i++)
            {
                total += _wallets[i].Cash;
            }

            return total;
        }

        public static string Snapshot(IItemStore store)
        {
            var text = new StringBuilder(256);
            if (store is NpcWallet wallet)
            {
                text.Append("w:").Append(wallet.Cash);
                IReadOnlyList<NpcWalletLine> lines = wallet.Lines;
                for (int i = 0; i < lines.Count; i++)
                {
                    NpcWalletLine line = lines[i];
                    text.Append(';').Append(line.DefId).Append(',').Append(line.Quality)
                        .Append(',').Append(line.StolenFromOwnerKey).Append(',').Append(line.Quantity)
                        .Append(',').Append(line.Removed ? 1 : 0).Append(',').Append((int)line.Source);
                }

                return text.ToString();
            }

            IReadOnlyList<ItemInstance> contents = store.Contents;
            var rows = new List<ItemInstance>(contents.Count);
            for (int i = 0; i < contents.Count; i++)
            {
                rows.Add(contents[i]);
            }

            rows.Sort(CompareInstances);
            for (int i = 0; i < rows.Count; i++)
            {
                ItemInstance item = rows[i];
                text.Append(';').Append(item.DefId).Append(',').Append(item.Quality)
                    .Append(',').Append(item.StolenFromOwnerKey).Append(',').Append(item.Quantity);
            }

            return text.ToString();
        }

        private static int CompareInstances(ItemInstance left, ItemInstance right)
        {
            int byId = string.CompareOrdinal(left.DefId, right.DefId);
            if (byId != 0)
            {
                return byId;
            }

            if (left.Quality != right.Quality)
            {
                return left.Quality.CompareTo(right.Quality);
            }

            return left.StolenFromOwnerKey.CompareTo(right.StolenFromOwnerKey);
        }

        private void CheckNoNegative(int day)
        {
            for (int i = 0; i < _wallets.Count; i++)
            {
                NpcWallet wallet = _wallets[i];
                if (wallet.Cash < 0)
                {
                    NegativeViolations++;
                    Note("day " + day + " negative cash in " + wallet.Key);
                }

                IReadOnlyList<NpcWalletLine> lines = wallet.Lines;
                for (int j = 0; j < lines.Count; j++)
                {
                    if (lines[j].Quantity < 0)
                    {
                        NegativeViolations++;
                        Note("day " + day + " negative line in " + wallet.Key);
                    }
                }
            }
        }

        private void Note(string text)
        {
            if (FirstViolation == null)
            {
                FirstViolation = text;
            }
        }
    }
}
