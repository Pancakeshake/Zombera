// The two sides of a trade: items the player gives and items the NPC gives. Cash is an ordinary line.
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed class TradeOffer
    {
        private readonly List<TradeOfferLine> _playerGives = new List<TradeOfferLine>();
        private readonly List<TradeOfferLine> _npcGives = new List<TradeOfferLine>();

        public IReadOnlyList<TradeOfferLine> PlayerGives
        {
            get { return _playerGives; }
        }

        public IReadOnlyList<TradeOfferLine> NpcGives
        {
            get { return _npcGives; }
        }

        public bool IsEmpty
        {
            get { return _playerGives.Count == 0 && _npcGives.Count == 0; }
        }

        public TradeOffer AddPlayerGives(string defId, int quantity, byte quality, long stolenFromOwnerKey)
        {
            _playerGives.Add(new TradeOfferLine(defId, quantity, quality, stolenFromOwnerKey));
            return this;
        }

        public TradeOffer AddPlayerGives(string defId, int quantity, long stolenFromOwnerKey)
        {
            _playerGives.Add(new TradeOfferLine(defId, quantity, stolenFromOwnerKey));
            return this;
        }

        public TradeOffer AddPlayerGives(string defId, int quantity)
        {
            _playerGives.Add(new TradeOfferLine(defId, quantity));
            return this;
        }

        public TradeOffer AddPlayerGives(in ItemStackKey key, int quantity)
        {
            _playerGives.Add(new TradeOfferLine(key.DefId, quantity, key.Quality, key.StolenFromOwnerKey));
            return this;
        }

        public TradeOffer AddNpcGives(string defId, int quantity, byte quality, long stolenFromOwnerKey)
        {
            _npcGives.Add(new TradeOfferLine(defId, quantity, quality, stolenFromOwnerKey));
            return this;
        }

        public TradeOffer AddNpcGives(string defId, int quantity, long stolenFromOwnerKey)
        {
            _npcGives.Add(new TradeOfferLine(defId, quantity, stolenFromOwnerKey));
            return this;
        }

        public TradeOffer AddNpcGives(string defId, int quantity)
        {
            _npcGives.Add(new TradeOfferLine(defId, quantity));
            return this;
        }

        public TradeOffer AddNpcGives(in ItemStackKey key, int quantity)
        {
            _npcGives.Add(new TradeOfferLine(key.DefId, quantity, key.Quality, key.StolenFromOwnerKey));
            return this;
        }

        public TradeOffer AddPlayerCash(int dollars)
        {
            return AddPlayerGives(EconomyIds.CurrencyCash, dollars, EconomyIds.CurrencyCashQuality, 0);
        }

        public TradeOffer AddNpcCash(int dollars)
        {
            return AddNpcGives(EconomyIds.CurrencyCash, dollars, EconomyIds.CurrencyCashQuality, 0);
        }

        public void Clear()
        {
            _playerGives.Clear();
            _npcGives.Clear();
        }
    }
}
