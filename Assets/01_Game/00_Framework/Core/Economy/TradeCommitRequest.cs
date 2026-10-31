// Everything TryCommit needs to validate and build one atomic ItemTransaction.
using Zombera.Inventory;

namespace Zombera.Economy
{
    public readonly struct TradeCommitRequest
    {
        public readonly TradeOffer Offer;
        public readonly IItemStore PlayerStore;
        public readonly NpcWallet Wallet;
        public readonly PriceModel Prices;
        public readonly TraderContext Trader;
        public readonly PlayerTradeSkills Skills;
        public readonly int Day;
        public readonly int ExistingTransactionId;

        public TradeCommitRequest(
            TradeOffer offer,
            IItemStore playerStore,
            NpcWallet wallet,
            PriceModel prices,
            TraderContext trader,
            PlayerTradeSkills skills,
            int day,
            int existingTransactionId)
        {
            Offer = offer;
            PlayerStore = playerStore;
            Wallet = wallet;
            Prices = prices;
            Trader = trader;
            Skills = skills;
            Day = day;
            ExistingTransactionId = existingTransactionId;
        }
    }
}
