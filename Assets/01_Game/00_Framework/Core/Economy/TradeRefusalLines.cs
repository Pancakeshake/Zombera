// Scope (money-trade P5a): TradeRefusal -> the dialogue line cell the talk panel shows. Lives beside
// TradeRefusal in Zombera.Core/Economy rather than Core/Social because the offline corpus validator links
// Core/Social only and must not be made to compile this Economy dependency.
using Zombera.Economy;

namespace Zombera.Social
{
    public static class TradeRefusalLines
    {
        /// <summary>
        ///     The corpus keys lines by option x outcome, so the readable reasons map onto its two negative
        ///     refusal cells: trust and a personal refusal are Angry, cash/stock and every unreadable reason are
        ///     a plain decline. Never throws: an unknown or future TradeRefusal member falls through to the
        ///     generic decline.
        /// </summary>
        public static LineOutcome LineFor(TradeRefusal refusal)
        {
            switch (refusal)
            {
                case TradeRefusal.TrustTooLow:
                case TradeRefusal.NpcRefused:
                    return LineOutcome.Angry;

                default:
                    return LineOutcome.Refuse;
            }
        }
    }
}
