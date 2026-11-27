// Host wrapper over TradeOffer + evaluation for the UI. Loot mode is the same list, with no prices.
using System;
using System.Collections.Generic;
using Zombera.AI.Turning;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;

namespace Zombera.Economy.Host
{
    public enum TradeSessionMode
    {
        Trade = 0,
        Loot = 1
    }

    public readonly struct TradeSessionLine
    {
        public readonly string DefId;
        public readonly int Quantity;
        public readonly byte Quality;
        public readonly long StolenFromOwnerKey;

        public TradeSessionLine(string defId, int quantity, byte quality, long stolenFromOwnerKey)
        {
            DefId = defId ?? string.Empty;
            Quantity = quantity;
            Quality = quality;
            StolenFromOwnerKey = stolenFromOwnerKey;
        }

        public ItemStackKey Key => new ItemStackKey(DefId, Quality, StolenFromOwnerKey);
    }

    /// <summary>
    ///     One open trade or loot interaction. Add/remove lines, change quantities, read the live quote, then
    ///     Accept(). Trade commits through <see cref="TradeTransaction" />; loot moves the selected NPC lines in
    ///     one Inventory transaction.
    /// </summary>
    public sealed class TradeSession
    {
        private readonly EconomyService _owner;
        private readonly TradeSessionMode _mode;
        private readonly Unit _talker;
        private readonly Unit _counterparty;
        private readonly NpcWallet _wallet;
        private readonly IItemStore _lootStore;
        private readonly TraderContext _trader;
        private readonly PlayerTradeSkills _skills;
        private readonly double _collapse01;
        private readonly int _day;
        private readonly IItemStore _playerStore;
        private readonly Func<bool> _validateTrade;
        private readonly List<TradeSessionLine> _playerLines = new List<TradeSessionLine>(8);
        private readonly List<TradeSessionLine> _npcLines = new List<TradeSessionLine>(16);
        private readonly TradeOffer _offer = new TradeOffer();
        private TradeEvaluation _evaluation;
        private bool _closed;

        internal TradeSession(
            EconomyService owner,
            TradeSessionMode mode,
            Unit talker,
            NpcWallet wallet,
            TraderContext trader,
            PlayerTradeSkills skills,
            double collapse01,
            int day,
            IItemStore playerStore,
            Unit counterparty = null,
            IItemStore lootStore = null,
            Func<bool> validateTrade = null)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _mode = mode;
            _talker = talker;
            _counterparty = counterparty;
            _wallet = wallet;
            _lootStore = lootStore;
            if (_mode == TradeSessionMode.Trade && _wallet == null)
            {
                throw new ArgumentNullException(nameof(wallet));
            }

            if (_mode == TradeSessionMode.Loot && _wallet == null && _lootStore == null)
            {
                throw new ArgumentException("Loot needs a wallet or a bag store.");
            }

            _trader = trader;
            _skills = skills;
            _collapse01 = collapse01;
            _day = day;
            _playerStore = playerStore;
            _validateTrade = validateTrade;
            Refresh();
        }

        /// <summary>Raised after every offer/quantity change so the window refreshes without polling.</summary>
        public event Action Changed;

        public TradeSessionMode Mode => _mode;
        public string NpcKey => _wallet != null ? _wallet.Key : string.Empty;
        public Unit Talker => _talker;
        public Unit Counterparty => _counterparty;
        public NpcWallet Wallet => _wallet;
        public IItemStore NpcStore => _lootStore ?? (IItemStore)_wallet;
        public IItemStore PlayerStore => _playerStore;
        public IReadOnlyList<TradeSessionLine> PlayerLines => _playerLines;
        public IReadOnlyList<TradeSessionLine> NpcLines => _npcLines;
        public TradeEvaluation Evaluation => _evaluation;
        public bool IsClosed => _closed;
        public bool HasNpcGoods => _npcLines.Count > 0;
        public bool IsAcceptable => _mode == TradeSessionMode.Loot
            ? HasNpcGoods && _playerStore != null
            : _evaluation.Accept && !_offer.IsEmpty;
        public TradeRefusal Refusal => _evaluation.Refusal;
        public int CashToBalance => _mode == TradeSessionMode.Trade ? _evaluation.CashToBalance : 0;
        public double ValueToNpc => _mode == TradeSessionMode.Trade ? _evaluation.ValueToNpc : 0.0;
        public double ValueFromNpc => _mode == TradeSessionMode.Trade ? _evaluation.ValueFromNpc : 0.0;
        public double CashWorth => Zombera.Economy.CashWorth.W(_collapse01);
        public int PlayerCash => _playerStore != null ? _playerStore.Count(EconomyIds.CurrencyCash) : 0;
        public int NpcCash => _wallet != null ? _wallet.Cash : 0;

        public bool AddPlayerLine(string defId, int quantity, byte quality = 1, long stolenFromOwnerKey = 0)
        {
            if (_mode != TradeSessionMode.Trade || _closed) return false;
            AddLine(_playerLines, defId, quantity, quality, stolenFromOwnerKey);
            Refresh();
            return true;
        }

        public bool AddNpcLine(string defId, int quantity, byte quality = 1, long stolenFromOwnerKey = 0)
        {
            if (_closed) return false;
            AddLine(_npcLines, defId, quantity, quality, stolenFromOwnerKey);
            Refresh();
            return true;
        }

        public bool AddPlayerCash(int dollars)
        {
            return AddPlayerLine(EconomyIds.CurrencyCash, dollars, EconomyIds.CurrencyCashQuality, 0);
        }

        public bool AddNpcCash(int dollars)
        {
            return AddNpcLine(EconomyIds.CurrencyCash, dollars, EconomyIds.CurrencyCashQuality, 0);
        }

        public void AddAllNpcGoods()
        {
            var contents = NpcStore.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                AddLine(_npcLines, item.DefId, item.Quantity, (byte)item.Quality, item.StolenFromOwnerKey);
            }

            Refresh();
        }

        public void RemovePlayerLine(int index)
        {
            RemoveAt(_playerLines, index);
            Refresh();
        }

        public void RemoveNpcLine(int index)
        {
            RemoveAt(_npcLines, index);
            Refresh();
        }

        /// <summary>Loot "Take": keeps one selected stack and removes the rest in a single refresh.</summary>
        public void KeepOnlyNpcLine(int index)
        {
            if (_closed || index < 0 || index >= _npcLines.Count) return;
            var keep = _npcLines[index];
            _npcLines.Clear();
            _npcLines.Add(keep);
            Refresh();
        }

        public bool SetPlayerQuantity(int index, int quantity)
        {
            var changed = SetQuantity(_playerLines, index, quantity);
            if (changed) Refresh();
            return changed;
        }

        public bool SetNpcQuantity(int index, int quantity)
        {
            var changed = SetQuantity(_npcLines, index, quantity);
            if (changed) Refresh();
            return changed;
        }

        public void ClearOffer()
        {
            _playerLines.Clear();
            _npcLines.Clear();
            Refresh();
        }

        public int BuyPrice(string defId, byte quality = 1)
        {
            return _mode == TradeSessionMode.Trade
                ? _owner.Prices.BuyPriceDollars(defId, quality, _trader, _skills)
                : 0;
        }

        public int SellPrice(string defId, bool stolen = false)
        {
            if (_mode != TradeSessionMode.Trade) return 0;
            var held = _wallet != null ? _wallet.Count(defId) : 0;
            return _owner.Prices.SellPriceDollars(defId, _trader, _skills, held, stolen);
        }

        public int NpcHeld(string defId)
        {
            return _wallet != null ? _wallet.Count(defId) : 0;
        }

        public double UnitValue(string defId, byte quality = 1)
        {
            return _owner.Prices.UnitValue(defId, quality, _collapse01);
        }

        public TradeCommitResult Accept()
        {
            if (_closed || _playerStore == null) return Failure(TradeRefusal.InvalidOffer);
            return _mode == TradeSessionMode.Loot ? AcceptLoot() : AcceptTrade();
        }

        public void Close()
        {
            if (_closed) return;
            _owner.CloseSession();
        }

        internal void MarkClosed()
        {
            _closed = true;
        }

        private TradeCommitResult AcceptTrade()
        {
            if (_validateTrade != null && !_validateTrade())
                return Failure(TradeRefusal.StaleHoldings);
            Refresh();
            if (_offer.IsEmpty || !_evaluation.IsValid)
            {
                return Failure(_evaluation.Refusal != TradeRefusal.None
                    ? _evaluation.Refusal
                    : TradeRefusal.InvalidOffer);
            }

            var request = new TradeCommitRequest(
                _offer,
                _playerStore,
                _wallet,
                _owner.Prices,
                _trader,
                _skills,
                _day,
                0);
            var result = _owner.Transactions.TryCommit(request);
            if (!result.Ok) return result;

            if (result.NegotiationXp > 0 && _talker != null && _talker.Stats != null)
            {
                _talker.Stats.RecordStatExperience(UnitStatKey.Negotiation, result.NegotiationXp);
            }

            _owner.CloseSession();
            return result;
        }

        private TradeCommitResult AcceptLoot()
        {
            if (_npcLines.Count == 0) return Failure(TradeRefusal.NoStock);

            // A target that woke (or stopped being downed) while the window was open cannot be looted stale.
            if (_counterparty != null && !OwnerDeadOrTurned(_counterparty) &&
                !EconomyService.IsDowned(_counterparty))
            {
                return Failure(TradeRefusal.StaleHoldings);
            }

            var personId = _counterparty != null ? PopulationPersonId.Of(_counterparty) : -1;
            var ownerUnavailable = _counterparty == null || OwnerDeadOrTurned(_counterparty);
            var walletKey = _wallet != null ? _wallet.Key : null;
            var decision = LootTheftRules.Decide(personId, walletKey, ownerUnavailable);
            var source = NpcStore;
            var tx = new ItemTransaction();
            for (var i = 0; i < _npcLines.Count; i++)
            {
                var line = _npcLines[i];
                var key = line.Key;
                tx.Add(source, _playerStore, in key, line.Quantity, decision.IsTheft ? decision.OwnerKey : 0L);
            }

            var applied = ItemTransactions.TryApply(in tx);
            if (applied != ItemTransactionResult.Ok)
            {
                return Failure(applied == ItemTransactionResult.TargetFull
                    ? TradeRefusal.PlayerOverweight
                    : TradeRefusal.StaleHoldings);
            }

            // Report only after the transfer succeeded; the witness check belongs to the reporter.
            if (decision.IsTheft && _talker != null)
            {
                var point = _counterparty != null ? _counterparty.transform.position : _talker.transform.position;
                InventorySeams.TheftReporter.ReportTheft(
                    _talker,
                    new WorldPoint(point.x, point.y, point.z),
                    decision.OwnerKey);
            }

            var value = 0.0;
            _owner.CloseSession();
            return new TradeCommitResult(true, TradeRefusal.None, 0, 0, 0, value);
        }

        private static bool OwnerDeadOrTurned(Unit unit)
        {
            if (unit == null) return true;
            if (unit.Health != null && unit.Health.IsDead) return true;
            if (unit.Role == UnitRole.Zombie) return true;
            var turn = unit.GetComponent<TurnEligibility>();
            return turn != null && turn.AlreadyTurned;
        }

        private void Refresh()
        {
            if (_mode == TradeSessionMode.Trade)
            {
                BuildOffer();
                _evaluation = TradeEvaluator.Evaluate(
                    _offer,
                    _trader,
                    _skills,
                    _owner.Prices,
                    _wallet,
                    PlayerCash);
            }

            Changed?.Invoke();
        }

        private void BuildOffer()
        {
            _offer.Clear();
            for (var i = 0; i < _playerLines.Count; i++)
            {
                var line = _playerLines[i];
                _offer.AddPlayerGives(line.DefId, line.Quantity, line.Quality, line.StolenFromOwnerKey);
            }

            for (var i = 0; i < _npcLines.Count; i++)
            {
                var line = _npcLines[i];
                _offer.AddNpcGives(line.DefId, line.Quantity, line.Quality, line.StolenFromOwnerKey);
            }
        }

        private static void AddLine(
            List<TradeSessionLine> lines,
            string defId,
            int quantity,
            byte quality,
            long stolenFromOwnerKey)
        {
            if (string.IsNullOrEmpty(defId) || quantity <= 0) return;

            if (string.Equals(defId, EconomyIds.CurrencyCash, StringComparison.Ordinal))
            {
                quality = EconomyIds.CurrencyCashQuality;
                stolenFromOwnerKey = 0;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var existing = lines[i];
                if (!string.Equals(existing.DefId, defId, StringComparison.Ordinal)
                    || existing.Quality != quality
                    || existing.StolenFromOwnerKey != stolenFromOwnerKey)
                {
                    continue;
                }

                lines[i] = new TradeSessionLine(defId, existing.Quantity + quantity, quality, stolenFromOwnerKey);
                return;
            }

            lines.Add(new TradeSessionLine(defId, quantity, quality, stolenFromOwnerKey));
        }

        private static void RemoveAt(List<TradeSessionLine> lines, int index)
        {
            if (index >= 0 && index < lines.Count) lines.RemoveAt(index);
        }

        private static bool SetQuantity(List<TradeSessionLine> lines, int index, int quantity)
        {
            if (index < 0 || index >= lines.Count) return false;
            if (quantity <= 0)
            {
                lines.RemoveAt(index);
                return true;
            }

            var line = lines[index];
            lines[index] = new TradeSessionLine(line.DefId, quantity, line.Quality, line.StolenFromOwnerKey);
            return true;
        }

        private static TradeCommitResult Failure(TradeRefusal refusal)
        {
            return new TradeCommitResult(false, refusal, 0, 0, 0, 0.0);
        }
    }
}
