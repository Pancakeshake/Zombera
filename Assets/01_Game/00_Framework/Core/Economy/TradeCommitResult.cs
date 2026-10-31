// What a commit returns: the id, the refusal, and the Trust/XP awards that were not applied here.
namespace Zombera.Economy
{
    public readonly struct TradeCommitResult
    {
        public readonly bool Ok;
        public readonly TradeRefusal Refusal;
        public readonly int TransactionId;
        public readonly int TrustAwarded;
        public readonly int NegotiationXp;
        public readonly double ValueTraded;

        public TradeCommitResult(
            bool ok,
            TradeRefusal refusal,
            int transactionId,
            int trustAwarded,
            int negotiationXp,
            double valueTraded)
        {
            Ok = ok;
            Refusal = refusal;
            TransactionId = transactionId;
            TrustAwarded = trustAwarded;
            NegotiationXp = negotiationXp;
            ValueTraded = valueTraded;
        }
    }
}
