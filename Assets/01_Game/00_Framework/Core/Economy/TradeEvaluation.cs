// The priced result of one offer: both sides in vu, the balancing cash, and the accept flag.
namespace Zombera.Economy
{
    public readonly struct TradeEvaluation
    {
        public readonly double ValueToNpc;
        public readonly double ValueFromNpc;
        public readonly int CashToBalance;
        public readonly bool IsValid;
        public readonly bool Accept;
        public readonly TradeRefusal Refusal;
        public readonly int TrustDelta;

        public TradeEvaluation(
            double valueToNpc,
            double valueFromNpc,
            int cashToBalance,
            bool isValid,
            bool accept,
            TradeRefusal refusal,
            int trustDelta)
        {
            ValueToNpc = valueToNpc;
            ValueFromNpc = valueFromNpc;
            CashToBalance = cashToBalance;
            IsValid = isValid;
            Accept = accept;
            Refusal = refusal;
            TrustDelta = trustDelta;
        }
    }
}
