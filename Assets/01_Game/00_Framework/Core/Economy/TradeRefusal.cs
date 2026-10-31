// Why a trade was refused (or could not be committed).
namespace Zombera.Economy
{
    public enum TradeRefusal
    {
        None = 0,
        TrustTooLow = 1,
        CivilianRefusesCategory = 2,
        CivilianRefusesStolen = 3,
        OwnerRefusesStolen = 4,
        CashRefused = 5,
        CashUnavailable = 6,
        InvalidOffer = 7,
        StaleHoldings = 8,
        PlayerOverweight = 9,
        NpcRefused = 10,
        StaleTransaction = 11,
        NoStock = 12,
        NoNpc = 13,
        WrongMode = 14
    }
}
