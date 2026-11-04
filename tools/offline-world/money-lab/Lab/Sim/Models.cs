// Shared E1 model types: settlement/roster rows, agents and the two outbreak curves.
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.NpcDialogueLab.Lab.Data;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public enum CollapseCurve
    {
        None = 0,
        Slow = 1,
        Fast = 2
    }

    public static class Outbreak
    {
        public const int Days = 30;

        public static double CollapseAt(CollapseCurve curve, int day)
        {
            if (day <= 0)
            {
                return 0.0;
            }

            switch (curve)
            {
                case CollapseCurve.Slow:
                    return 0.9 * SmoothStep(5.0, 30.0, day);
                case CollapseCurve.Fast:
                    return 0.9 * SmoothStep(2.0, 9.0, day);
                default:
                    return 0.0;
            }
        }

        public static string Name(CollapseCurve curve)
        {
            switch (curve)
            {
                case CollapseCurve.Slow:
                    return "slow";
                case CollapseCurve.Fast:
                    return "fast";
                default:
                    return "none";
            }
        }

        /// <summary>First day (1..30) the curve reaches the PLAN restock stop, or 0 when it never does.</summary>
        public static int StopDay(CollapseCurve curve)
        {
            for (int day = 1; day <= Days; day++)
            {
                if (CollapseAt(curve, day) >= EconomyTuning.Default.RestockCollapseStop)
                {
                    return day;
                }
            }

            return 0;
        }

        private static double SmoothStep(double edge0, double edge1, double x)
        {
            double t = (x - edge0) / (edge1 - edge0);
            if (t < 0.0)
            {
                t = 0.0;
            }
            else if (t > 1.0)
            {
                t = 1.0;
            }

            return t * t * (3.0 - 2.0 * t);
        }
    }

    public sealed class SettlementInfo
    {
        public string Id;
        public string Name;
        public double CenterX;
        public double CenterZ;
        public int AssignedHouses;
    }

    /// <summary>One census person with every derived fact the sim needs, built once and reused by every run.</summary>
    public sealed class RosterEntry
    {
        public CensusPerson Person;
        public int PersonId;
        public int Negotiation;
        public int Perception;
        public int ProfileCash;
        public bool IsTrader;
        public bool Promoted;
        public StockTemplate Template;
        public double BaseSpread;
        public long OwnerKey;
        public string WalletKey;
    }

    public sealed class CityRoster
    {
        public SettlementInfo Settlement;
        public List<RosterEntry> People = new List<RosterEntry>();
        public int TraderCount;
        public List<string> PromotedNames = new List<string>();
    }

    public sealed class City
    {
        public CityRoster Roster;
        public List<NpcAgent> Agents = new List<NpcAgent>();
        public CollapseCurve Curve;

        public string Name
        {
            get { return Roster.Settlement.Name; }
        }

        public double CollapseAt(int day)
        {
            return Outbreak.CollapseAt(Curve, day);
        }

        public double WorthAt(int day)
        {
            return CashWorth.W(CollapseAt(day));
        }
    }

    public sealed class NpcAgent
    {
        public RosterEntry Roster;
        public NpcWallet Wallet;
        public NpcSocialState State;

        public bool IsTrader
        {
            get { return Roster.IsTrader; }
        }

        public string WalletKey
        {
            get { return Roster.WalletKey; }
        }
    }
}
