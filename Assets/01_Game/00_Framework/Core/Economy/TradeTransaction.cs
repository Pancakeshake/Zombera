// PLAN section 5 commit: re-validate, capacity-check, build ONE ItemTransaction, apply, then award.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed class TradeTransaction
    {
        private readonly List<TradeCommitResult> _committed = new List<TradeCommitResult>();
        private readonly EconomyTuning _tuning;
        private int _nextId = 1;

        public TradeTransaction()
            : this(EconomyTuning.Default)
        {
        }

        public TradeTransaction(EconomyTuning tuning)
        {
            _tuning = tuning ?? EconomyTuning.Default;
        }

        public int NextTransactionId
        {
            get { return _nextId; }
        }

        /// <summary>
        ///     Restores the next transaction id after a save load. The smallest accepted value is the first id
        ///     that cannot collide with a transaction already committed by this instance (committed max + 1);
        ///     anything lower is rejected and the counter is left unchanged, so a saved retry id never reuses one.
        /// </summary>
        /// <returns><c>true</c> when <paramref name="nextId" /> was accepted and installed.</returns>
        public bool RestoreNextTransactionId(int nextId)
        {
            if (nextId < NextSafeTransactionId())
            {
                return false;
            }

            _nextId = nextId;
            return true;
        }

        private int NextSafeTransactionId()
        {
            var committedMax = 0;
            for (var i = 0; i < _committed.Count; i++)
            {
                if (_committed[i].TransactionId > committedMax)
                {
                    committedMax = _committed[i].TransactionId;
                }
            }

            return committedMax + 1;
        }

        public int CommittedCount
        {
            get { return _committed.Count; }
        }

        public TradeCommitResult TryCommit(TradeCommitRequest request)
        {
            if (request.ExistingTransactionId > 0)
            {
                return Replay(request.ExistingTransactionId);
            }

            if (request.Offer == null || request.PlayerStore == null || request.Wallet == null || request.Prices == null)
            {
                return Failure(TradeRefusal.InvalidOffer);
            }

            var evaluation = TradeEvaluator.Evaluate(
                request.Offer,
                request.Trader,
                request.Skills,
                request.Prices,
                request.Wallet,
                request.PlayerStore.Count(EconomyIds.CurrencyCash));
            if (evaluation.Refusal == TradeRefusal.OwnerRefusesStolen)
            {
                return Failure(TradeRefusal.OwnerRefusesStolen, evaluation.TrustDelta);
            }

            if (evaluation.Refusal != TradeRefusal.None)
            {
                return Failure(evaluation.Refusal, evaluation.TrustDelta);
            }

            if (!evaluation.IsValid || request.Offer.IsEmpty)
            {
                return Failure(TradeRefusal.InvalidOffer);
            }

            var refusal = ValidateHoldings(request.Offer, request.PlayerStore, request.Wallet);
            if (refusal != TradeRefusal.None)
            {
                return Failure(refusal);
            }

            refusal = ValidateCapacity(request.Offer, request.PlayerStore, request.Wallet);
            if (refusal != TradeRefusal.None)
            {
                return Failure(refusal);
            }

            var tx = BuildTransaction(request.Offer, request.PlayerStore, request.Wallet);
            var applied = ItemTransactions.TryApply(in tx);
            if (applied != ItemTransactionResult.Ok)
            {
                return Failure(MapFailure(applied));
            }

            return RecordSuccess(request, evaluation);
        }

        private TradeCommitResult RecordSuccess(TradeCommitRequest request, TradeEvaluation evaluation)
        {
            var id = _nextId;
            _nextId++;
            var valueTraded = evaluation.ValueToNpc + evaluation.ValueFromNpc;
            var trust = request.Wallet.TryRecordTrustGain(request.Day);
            var xp = NegotiationXpFor(valueTraded);
            var result = new TradeCommitResult(true, TradeRefusal.None, id, trust, xp, valueTraded);
            _committed.Add(result);
            return result;
        }

        private TradeCommitResult Replay(int transactionId)
        {
            for (var i = 0; i < _committed.Count; i++)
            {
                if (_committed[i].TransactionId == transactionId)
                {
                    return _committed[i];
                }
            }

            return Failure(TradeRefusal.StaleTransaction);
        }

        private int NegotiationXpFor(double valueTraded)
        {
            var raw = Math.Round(
                _tuning.XpBase + valueTraded / _tuning.XpValueDivisor,
                MidpointRounding.AwayFromZero);
            if (raw <= 0.0)
            {
                return 0;
            }

            return raw > _tuning.XpCap ? _tuning.XpCap : (int)raw;
        }

        private static TradeRefusal ValidateHoldings(TradeOffer offer, IItemStore playerStore, NpcWallet wallet)
        {
            var lines = offer.PlayerGives;
            for (var i = 0; i < lines.Count; i++)
            {
                if (!HasHolding(playerStore, lines[i]))
                {
                    return TradeRefusal.StaleHoldings;
                }
            }

            lines = offer.NpcGives;
            for (var i = 0; i < lines.Count; i++)
            {
                if (!HasHolding(wallet, lines[i]))
                {
                    return TradeRefusal.StaleHoldings;
                }
            }

            return TradeRefusal.None;
        }

        private static bool HasHolding(IItemStore store, TradeOfferLine line)
        {
            if (store == null || line.Quantity <= 0)
            {
                return false;
            }

            var key = line.Key;
            return store.Count(in key) >= line.Quantity;
        }

        private static TradeRefusal ValidateCapacity(TradeOffer offer, IItemStore playerStore, NpcWallet wallet)
        {
            var lines = offer.PlayerGives;
            for (var i = 0; i < lines.Count; i++)
            {
                var key = lines[i].Key;
                if (!wallet.CanAdd(in key, lines[i].Quantity))
                {
                    return TradeRefusal.NpcRefused;
                }
            }

            lines = offer.NpcGives;
            for (var i = 0; i < lines.Count; i++)
            {
                var key = lines[i].Key;
                if (!playerStore.CanAdd(in key, lines[i].Quantity))
                {
                    return TradeRefusal.PlayerOverweight;
                }
            }

            return TradeRefusal.None;
        }

        private static ItemTransaction BuildTransaction(TradeOffer offer, IItemStore playerStore, NpcWallet wallet)
        {
            var tx = new ItemTransaction();
            var lines = offer.PlayerGives;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var key = line.Key;
                tx.Add(playerStore, wallet, in key, line.Quantity, 0);
            }

            lines = offer.NpcGives;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var key = line.Key;
                tx.Add(wallet, playerStore, in key, line.Quantity, 0);
            }

            return tx;
        }

        private static TradeRefusal MapFailure(ItemTransactionResult result)
        {
            switch (result)
            {
                case ItemTransactionResult.InsufficientSource:
                    return TradeRefusal.StaleHoldings;
                case ItemTransactionResult.Reserved:
                    return TradeRefusal.StaleHoldings;
                case ItemTransactionResult.TargetFull:
                    return TradeRefusal.PlayerOverweight;
                default:
                    return TradeRefusal.InvalidOffer;
            }
        }

        private static TradeCommitResult Failure(TradeRefusal refusal)
        {
            return Failure(refusal, 0);
        }

        private static TradeCommitResult Failure(TradeRefusal refusal, int trustAwarded)
        {
            return new TradeCommitResult(false, refusal, 0, trustAwarded, 0, 0.0);
        }
    }
}
