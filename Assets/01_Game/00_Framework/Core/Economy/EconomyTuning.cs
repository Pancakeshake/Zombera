// Every constant from PLAN sections 3, 4 and 5 in one immutable tuning object.
namespace Zombera.Economy
{
    public sealed class EconomyTuning
    {
        public static EconomyTuning Default { get; } = new EconomyTuning();

        // Section 3: item quality tiers (Crafting, agreed). Default stock and examples are Normal.
        public readonly byte DefaultItemQuality = 1;
        public readonly double QualityPoor = 0.6;
        public readonly double QualityNormal = 1.0;
        public readonly double QualityGood = 1.3;
        public readonly double QualityExcellent = 1.7;
        public readonly double QualityMasterwork = 2.5;

        // Section 2: cash worth W(c).
        public readonly double CashFloor = 0.05;
        public readonly double CashDevaluation = 0.95;
        public readonly double CashSmoothstepLow = 0.25;
        public readonly double CashSmoothstepHigh = 0.90;
        public readonly double CashAcceptThreshold = 0.15;

        // Section 3: skill, attitude, spread.
        public readonly double SkillNegotiationWeight = 0.75;
        public readonly double SkillCharmWeight = 0.25;
        public readonly double NpcResistanceScale = 0.30;
        public readonly double AttitudeTrustWeight = 0.10;
        public readonly double AttitudeMoodWeight = 0.05;
        public readonly double SpreadSkillReduction = 0.70;
        public readonly double SpreadMin = 0.05;
        public readonly double SpreadMax = 0.90;
        public readonly double TraderBaseSpread = 0.30;
        public readonly double CivilianBaseSpread = 0.45;
        public readonly double GreedySpreadMultiplier = 1.15;

        // Section 4: a store has one owner; only this share of store-owner seeds trade.
        public readonly double TraderOwnerChance = 0.15;

        // Section 3: stock factor, fence, scarcity.
        public readonly double StockFactorBase = 0.95;
        public readonly double StockFactorMin = 0.50;
        public readonly double FenceMultiplier = 0.60;
        public readonly double FoodScarcity = 2.0;
        public readonly double VitaminScarcity = 2.0;
        public readonly double MedicalScarcity = 3.0;
        public readonly double AmmoScarcity = 2.0;
        public readonly double WeaponScarcity = 1.0;
        public readonly double MaterialScarcity = 0.5;
        public readonly double GenericScarcity = -0.4;

        // Section 5: trust and XP awards.
        public readonly double TrustRefusalThreshold = -50.0;
        public readonly int OwnerRefusalTrustDelta = -15;
        public readonly int TrustGainPerTrade = 1;
        public readonly int TrustGainDailyCap = 10;
        public readonly double XpBase = 2.0;
        public readonly double XpValueDivisor = 1000.0;
        public readonly int XpCap = 10;

        // Section 4: restock, till, stock sizes and pockets.
        public readonly int RestockDays = 3;
        public readonly double RestockCashFraction = 0.25;
        public readonly double RestockCollapseStop = 0.60;
        public readonly int TillCap = 40000;
        public readonly int TillMultiplier = 4;
        public readonly int TillFlat = 4000;
        public readonly int TraderStockMin = 8;
        public readonly int TraderStockMax = 20;
        public readonly int TraderStockQuantityMin = 1;
        public readonly int TraderStockQuantityMax = 6;
        public readonly int PocketMaxItems = 3;
        public readonly double PocketCashShareBase = 0.15;
        public readonly double PocketCashShareSkill = 0.35;
        public readonly int BuyPriceMinimum = 20;

        public EconomyTuning()
        {
        }

        public EconomyTuning(double stockFactorBase, double stockFactorMin)
        {
            StockFactorBase = stockFactorBase;
            StockFactorMin = stockFactorMin;
        }

        /// <summary>Lab-only knob: the default stays 0.25, a run may ask for a faster daily cash regen.</summary>
        public EconomyTuning(double stockFactorBase, double stockFactorMin, double restockCashFraction)
        {
            StockFactorBase = stockFactorBase;
            StockFactorMin = stockFactorMin;
            RestockCashFraction = restockCashFraction;
        }

        public double QualityMultiplier(byte tier)
        {
            switch (tier)
            {
                case 0:
                    return QualityPoor;
                case 1:
                    return QualityNormal;
                case 2:
                    return QualityGood;
                case 3:
                    return QualityExcellent;
                default:
                    return QualityMasterwork;
            }
        }
    }
}
