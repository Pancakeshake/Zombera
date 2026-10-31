// PLAN section 3 validity test: valueToNpc >= valueFromNpc, refusals, and cashToBalance.
using System;
using System.Collections.Generic;

namespace Zombera.Economy
{
    public static class TradeEvaluator
    {
        public static TradeEvaluation Evaluate(
            TradeOffer offer,
            TraderContext trader,
            PlayerTradeSkills skills,
            PriceModel prices,
            NpcWallet wallet,
            int playerCash)
        {
            if (offer == null || prices == null || offer.IsEmpty)
            {
                return Refused(TradeRefusal.InvalidOffer);
            }

            if (trader.Trust < EconomyTuning.Default.TrustRefusalThreshold)
            {
                return Refused(TradeRefusal.TrustTooLow);
            }

            var worth = CashWorth.W(trader.Collapse01);
            var valueToNpc = 0.0;
            var valueFromNpc = 0.0;
            var playerCashOffered = 0;
            var npcCashOffered = 0;
            var trustDelta = 0;

            var refusal = EvaluatePlayerGives(
                offer,
                trader,
                skills,
                prices,
                wallet,
                worth,
                ref valueToNpc,
                ref playerCashOffered,
                ref trustDelta);
            if (refusal != TradeRefusal.None)
            {
                return Refused(refusal, trustDelta);
            }

            refusal = EvaluateNpcGives(
                offer,
                trader,
                skills,
                prices,
                worth,
                ref valueFromNpc,
                ref npcCashOffered);
            if (refusal != TradeRefusal.None)
            {
                return Refused(refusal);
            }

            var valid = valueToNpc >= valueFromNpc;
            var npcCashHeld = wallet != null ? wallet.Cash : 0;
            var cashAvailable = playerCash >= playerCashOffered && npcCashHeld >= npcCashOffered;
            var finalRefusal = cashAvailable ? TradeRefusal.None : TradeRefusal.CashUnavailable;
            var accept = finalRefusal == TradeRefusal.None && valid;
            var cashToBalance = ComputeCashToBalance(valueFromNpc, valueToNpc, worth);
            return new TradeEvaluation(
                valueToNpc,
                valueFromNpc,
                cashToBalance,
                valid,
                accept,
                finalRefusal,
                trustDelta);
        }

        public static int ComputeCashToBalance(double valueFromNpc, double valueToNpc, double worth)
        {
            var deficit = valueFromNpc - valueToNpc;
            if (deficit > 0.0)
            {
                return PriceModel.ToInt(Math.Ceiling(deficit / worth));
            }

            return -PriceModel.ToInt(Math.Floor(-deficit / worth));
        }

        private static TradeRefusal EvaluatePlayerGives(
            TradeOffer offer,
            TraderContext trader,
            PlayerTradeSkills skills,
            PriceModel prices,
            NpcWallet wallet,
            double worth,
            ref double valueToNpc,
            ref int playerCashOffered,
            ref int trustDelta)
        {
            var pending = new Dictionary<string, int>(StringComparer.Ordinal);
            var lines = offer.PlayerGives;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Quantity <= 0 || string.IsNullOrEmpty(line.DefId))
                {
                    return TradeRefusal.InvalidOffer;
                }

                if (prices.IsCash(line.DefId))
                {
                    if (!CashWorth.AcceptsCash(trader.Collapse01))
                    {
                        return TradeRefusal.CashRefused;
                    }

                    playerCashOffered += line.Quantity;
                    valueToNpc += line.Quantity * worth;
                    continue;
                }

                if (!prices.TryGetItem(line.DefId, out _))
                {
                    return TradeRefusal.InvalidOffer;
                }

                if (!trader.IsTrader && prices.CivilianRefusesCategory(line.DefId))
                {
                    return TradeRefusal.CivilianRefusesCategory;
                }

                if (line.Key.StolenFromOwnerKey != 0)
                {
                    if (!trader.IsTrader)
                    {
                        return TradeRefusal.CivilianRefusesStolen;
                    }

                    if (trader.OwnerKey != 0 && trader.OwnerKey == line.Key.StolenFromOwnerKey)
                    {
                        trustDelta = EconomyTuning.Default.OwnerRefusalTrustDelta;
                        return TradeRefusal.OwnerRefusesStolen;
                    }
                }

                var held = wallet != null ? wallet.Count(line.DefId) : 0;
                pending.TryGetValue(line.DefId, out var alreadyOffered);
                var stolen = line.Key.StolenFromOwnerKey != 0;
                valueToNpc += prices.BidTotal(
                    line.DefId,
                    line.Key.Quality,
                    trader,
                    skills,
                    held + alreadyOffered,
                    line.Quantity,
                    stolen);
                pending[line.DefId] = alreadyOffered + line.Quantity;
            }

            return TradeRefusal.None;
        }

        private static TradeRefusal EvaluateNpcGives(
            TradeOffer offer,
            TraderContext trader,
            PlayerTradeSkills skills,
            PriceModel prices,
            double worth,
            ref double valueFromNpc,
            ref int npcCashOffered)
        {
            var lines = offer.NpcGives;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Quantity <= 0 || string.IsNullOrEmpty(line.DefId))
                {
                    return TradeRefusal.InvalidOffer;
                }

                if (prices.IsCash(line.DefId))
                {
                    if (!CashWorth.AcceptsCash(trader.Collapse01))
                    {
                        return TradeRefusal.CashRefused;
                    }

                    npcCashOffered += line.Quantity;
                    valueFromNpc += line.Quantity * worth;
                    continue;
                }

                if (!prices.TryGetItem(line.DefId, out _))
                {
                    return TradeRefusal.InvalidOffer;
                }

                valueFromNpc += prices.Ask(line.DefId, line.Key.Quality, trader, skills) * line.Quantity;
            }

            return TradeRefusal.None;
        }

        private static TradeEvaluation Refused(TradeRefusal refusal)
        {
            return Refused(refusal, 0);
        }

        private static TradeEvaluation Refused(TradeRefusal refusal, int trustDelta)
        {
            return new TradeEvaluation(0.0, 0.0, 0, false, false, refusal, trustDelta);
        }
    }
}
