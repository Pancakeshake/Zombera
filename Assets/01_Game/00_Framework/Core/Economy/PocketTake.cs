// TakePocket: one pocket line, or the Thieving cash share, moved as one ItemTransaction.
using System;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public static class PocketTake
    {
        public static int TakePocket(
            NpcWallet wallet,
            IItemStore thief,
            long victimOwnerKey,
            int thievingLevel,
            uint pocketSeed,
            EconomyTuning tuning)
        {
            if (wallet == null || thief == null)
            {
                return 0;
            }

            var settings = tuning ?? EconomyTuning.Default;
            var line = PickPocketLine(wallet, pocketSeed);
            if (line != null)
            {
                var key = line.Key;
                var tx = new ItemTransaction();
                tx.Add(wallet, thief, in key, line.Quantity, victimOwnerKey);
                return ItemTransactions.TryApply(in tx) == ItemTransactionResult.Ok ? 1 : 0;
            }

            var share = CashShare(wallet.Cash, thievingLevel, settings);
            if (share <= 0)
            {
                return 0;
            }

            var cashKey = new ItemStackKey(
                EconomyIds.CurrencyCash,
                EconomyIds.CurrencyCashQuality,
                0);
            var cashTx = new ItemTransaction();
            cashTx.Add(wallet, thief, in cashKey, share, 0);
            return ItemTransactions.TryApply(in cashTx) == ItemTransactionResult.Ok ? 1 : 0;
        }

        public static int CashShare(int cash, int thievingLevel, EconomyTuning tuning)
        {
            if (cash <= 0)
            {
                return 0;
            }

            var settings = tuning ?? EconomyTuning.Default;
            var share = settings.PocketCashShareBase
                + settings.PocketCashShareSkill * TradeSkill.E(thievingLevel);
            var amount = (int)Math.Round(cash * share, MidpointRounding.AwayFromZero);
            if (amount < 0)
            {
                return 0;
            }

            return amount > cash ? cash : amount;
        }

        private static NpcWalletLine PickPocketLine(NpcWallet wallet, uint pocketSeed)
        {
            var count = 0;
            for (var i = 0; i < wallet.Lines.Count; i++)
            {
                if (IsPocketLine(wallet.Lines[i]))
                {
                    count++;
                }
            }

            if (count == 0)
            {
                return null;
            }

            var wanted = (int)(pocketSeed % (uint)count);
            for (var i = 0; i < wallet.Lines.Count; i++)
            {
                var line = wallet.Lines[i];
                if (!IsPocketLine(line))
                {
                    continue;
                }

                if (wanted == 0)
                {
                    return line;
                }

                wanted--;
            }

            return null;
        }

        private static bool IsPocketLine(NpcWalletLine line)
        {
            return line != null
                && line.Source == WalletLineSource.Pocket
                && !line.Removed
                && line.Quantity > 0;
        }
    }
}
