// Player-store helpers: cash, holdings, mid-value net worth, and the core TradeTransaction wrappers.
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.MoneyLab
{
    public static class PlayerEconomy
    {
        public static readonly ItemStackKey CashKey = new ItemStackKey(
            EconomyIds.CurrencyCash,
            EconomyIds.CurrencyCashQuality,
            0);

        public static int Cash(IItemStore store)
        {
            return store.Count(EconomyIds.CurrencyCash);
        }

        public static double NetWorth(IItemStore store, PriceModel prices, double collapse)
        {
            double total = Cash(store) * CashWorth.W(collapse);
            IReadOnlyList<ItemInstance> contents = store.Contents;
            for (int i = 0; i < contents.Count; i++)
            {
                ItemInstance item = contents[i];
                if (string.Equals(item.DefId, EconomyIds.CurrencyCash, StringComparison.Ordinal))
                {
                    continue;
                }

                total += item.Quantity * prices.UnitValue(item.DefId, (byte)item.Quality, collapse);
            }

            return total;
        }

        /// <summary>Non-cash holdings sorted by defId/quality/stolen; deterministic for every consumer.</summary>
        public static List<ItemInstance> Holdings(IItemStore store)
        {
            var rows = new List<ItemInstance>();
            IReadOnlyList<ItemInstance> contents = store.Contents;
            for (int i = 0; i < contents.Count; i++)
            {
                ItemInstance item = contents[i];
                if (item.Quantity <= 0 || string.Equals(item.DefId, EconomyIds.CurrencyCash, StringComparison.Ordinal))
                {
                    continue;
                }

                rows.Add(item);
            }

            rows.Sort(CompareItems);
            return rows;
        }

        public static TraderContext Context(NpcAgent agent, double collapse)
        {
            return new TraderContext(
                agent.IsTrader,
                agent.Roster.BaseSpread,
                false,
                agent.Roster.Negotiation,
                agent.State.Trust,
                agent.State.Mood,
                collapse,
                agent.Roster.OwnerKey);
        }

        public static TradeCommitRequest Request(
            TradeOffer offer,
            TraderContext context,
            PlayerTradeSkills skills,
            PriceModel prices,
            IItemStore player,
            NpcWallet wallet,
            int day)
        {
            return new TradeCommitRequest(
                offer,
                player,
                wallet,
                prices,
                context,
                skills,
                day,
                0);
        }

        public static bool BuyUnit(
            World world,
            TradeTransaction transaction,
            NpcAgent agent,
            string defId,
            byte quality,
            double collapse,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            if (!CashWorth.AcceptsCash(collapse))
            {
                return false;
            }

            var key = new ItemStackKey(defId, quality, 0);
            if (agent.Wallet.Count(in key) < 1)
            {
                return false;
            }

            TraderContext context = Context(agent, collapse);
            int price = prices.BuyPriceDollars(defId, quality, context, skills);
            if (price < 1 || Cash(world.Player) < price)
            {
                return false;
            }

            var offer = new TradeOffer();
            offer.AddPlayerCash(price);
            offer.AddNpcGives(defId, 1, quality, 0);
            TradeCommitResult result = world.Audit.Commit(
                transaction,
                Request(offer, context, skills, prices, world.Player, agent.Wallet, day),
                world.Player,
                agent.Wallet);
            return result.Ok;
        }

        public static bool SellUnit(
            World world,
            TradeTransaction transaction,
            NpcAgent agent,
            string defId,
            byte quality,
            long stolenFromOwnerKey,
            double collapse,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            if (!CashWorth.AcceptsCash(collapse))
            {
                return false;
            }

            var key = new ItemStackKey(defId, quality, stolenFromOwnerKey);
            if (world.Player.Count(in key) < 1)
            {
                return false;
            }

            TraderContext context = Context(agent, collapse);
            int held = agent.Wallet.Count(defId);
            int price = prices.SellPriceDollars(
                defId, quality, context, skills, held, stolenFromOwnerKey != 0);
            if (price < 1 || agent.Wallet.Cash < price)
            {
                return false;
            }

            var offer = new TradeOffer();
            offer.AddPlayerGives(defId, 1, quality, stolenFromOwnerKey);
            offer.AddNpcCash(price);
            TradeCommitResult result = world.Audit.Commit(
                transaction,
                Request(offer, context, skills, prices, world.Player, agent.Wallet, day),
                world.Player,
                agent.Wallet);
            return result.Ok;
        }

        /// <summary>Barter one player item for as many units of the NPC's item as the bid covers (no cash line).</summary>
        public static bool Barter(
            World world,
            TradeTransaction transaction,
            NpcAgent agent,
            string giveDefId,
            byte giveQuality,
            long giveStolen,
            string takeDefId,
            byte takeQuality,
            double collapse,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            var giveKey = new ItemStackKey(giveDefId, giveQuality, giveStolen);
            var takeKey = new ItemStackKey(takeDefId, takeQuality, 0);
            if (world.Player.Count(in giveKey) < 1 || agent.Wallet.Count(in takeKey) < 1)
            {
                return false;
            }

            TraderContext context = Context(agent, collapse);
            double bid = prices.BidTotal(
                giveDefId, giveQuality, context, skills, agent.Wallet.Count(giveDefId), 1, giveStolen != 0);
            double ask = prices.Ask(takeDefId, takeQuality, context, skills);
            if (ask <= 0.0)
            {
                return false;
            }

            int quantity = (int)Math.Floor(bid / ask);
            int stock = agent.Wallet.Count(in takeKey);
            if (quantity > stock)
            {
                quantity = stock;
            }

            if (quantity < 1)
            {
                return false;
            }

            var offer = new TradeOffer();
            offer.AddPlayerGives(giveDefId, 1, giveQuality, giveStolen);
            offer.AddNpcGives(takeDefId, quantity, takeQuality, 0);
            TradeCommitResult result = world.Audit.Commit(
                transaction,
                Request(offer, context, skills, prices, world.Player, agent.Wallet, day),
                world.Player,
                agent.Wallet);
            return result.Ok;
        }

        private static int CompareItems(ItemInstance left, ItemInstance right)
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
    }
}
