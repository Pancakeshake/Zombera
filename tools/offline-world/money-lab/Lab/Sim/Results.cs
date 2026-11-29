// Deterministic result records shared by the strategies, the gates and the writers.
using System.Collections.Generic;

namespace Zombera.MoneyLab
{
    public sealed class StrategyRunResult
    {
        public string Strategy;
        public int Skill;
        public string Curve;
        public int Seed;
        public double VuPerDay;
        public double DollarsPerDay;
        public double First7DollarsPerDay;
        public double TotalDollars;
        public double NetWorthEnd;
        public double CashEnd;
        public double GoodsVuEnd;
        public double RealisedVu;
        public double RealisedVuPerDay;
        public List<double> DailyDollars = new List<double>();
        public int Jailed;
        public int FinesDollars;
        public int Asks;
        public int Successes;
        public int CritFails;
        public int OkApplications;
        public int FailedApplications;
        public long RestockRegen;
        public int ConservationViolations;
        public int NegativeViolations;
        public int RollbackViolations;
        public int RestockFormulaViolations;
        public string FirstViolation;
        public List<double> DailyTraderCash = new List<double>();
    }

    public sealed class StrategyAggregate
    {
        public string Strategy;
        public int Skill;
        public string Curve;
        public double MeanVuPerDay;
        public double MeanDollarsPerDay;
        public double MeanRealisedVuPerDay;
        public double MeanJailed;
        public double MeanFinesDollars;
    }

    public sealed class DayCensusRow
    {
        public int Day;
        public double Collapse;
        public double MedianTraderCash;
        public double MedianStockLines;
        public double MedianStockUnits;
    }

    public sealed class CurveCensus
    {
        public string Curve;
        public int StopDay;
        public List<DayCensusRow> Days = new List<DayCensusRow>();
    }

    public sealed class OccupationRow
    {
        public string Name;
        public bool Trader;
        public int Count;
    }

    public sealed class CitySummary
    {
        public string Name;
        public string SettlementId;
        public int AssignedHouses;
        public int PoolSize;
        public int Traders;
        public int Promoted;
        public List<string> PromotedNames = new List<string>();
        public List<OccupationRow> Occupations = new List<OccupationRow>();
        public double CenterX;
        public double CenterZ;
    }

    public sealed class ArbitrageResult
    {
        public int Pairs;
        public int BuyThenSell;
        public int SellThenBuy;
        public int Violations;
        public int Skipped;
        public string FirstViolation;
    }

    public sealed class CraftMarginRow
    {
        public string RecipeId;
        public string Station;
        public int InputLines;
        public int OutputLines;
        public double Buy;
        public double Sell;
        public double Ratio;
        public string Flag;
    }

    public sealed class BegSeries
    {
        public int Skill;
        public List<double> Dynamic = new List<double>();
        public List<double> Static = new List<double>();
        public List<double> Regen50 = new List<double>();
        public double DynamicFirst7;
        public double Dynamic30;
        public double StaticFirst7;
        public double Static30;
        public double Regen50First7;
        public double Regen50Thirty;
        public double TotalDecline;
        public double SocialDecline;
        public double DepletionDecline;
        public double DepletionShare;
    }

    public sealed class GateResult
    {
        public string Id;
        public string Name;
        public bool Pass;
        public string Detail;
    }

    public sealed class SimulationResult
    {
        public List<StrategyRunResult> Runs = new List<StrategyRunResult>();
        public List<StrategyAggregate> Aggregates = new List<StrategyAggregate>();
        public List<CurveCensus> Census = new List<CurveCensus>();
        public List<CitySummary> Cities = new List<CitySummary>();
        public List<GateResult> Gates = new List<GateResult>();
        public double[] BegMeans = new double[3];
        public double[] BegTargets = { 425.8, 734.2, 1025.8 };
        public List<BegSeries> BegSeries = new List<BegSeries>();
        public ArbitrageResult Arbitrage;
        public ArbitrageResult ArbitrageControl;
        public string CraftMarginNote = "pending Crafting's catalog";
        public List<string> CraftPrinters = new List<string>();
        public List<string> CraftBelowBand = new List<string>();
        public List<CraftMarginRow> CraftMargins = new List<CraftMarginRow>();
        public long RestockRegen;
        public int G4Violations;
        public string G4First;
        public int OkApplications;
        public int FailedApplications;
        public int ConservationViolations;
        public int NegativeViolations;
        public int RollbackViolations;
        public int RestockFormulaViolations;
        public string FirstViolation;
        public string SimulationHash;
        public string SecondSimulationHash;
        public List<string> Assumptions = new List<string>();
        public List<string> Shims = new List<string>();
        public ExploitResult Exploit;
    }
}
