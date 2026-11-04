// A fresh 30-day world: 200+200 wallets, the player store and the police sink, with a daily cash audit.
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public sealed class World
    {
        public readonly City CityA;
        public readonly City CityB;
        public readonly List<City> Cities;
        public readonly List<NpcAgent> AllAgents;
        public readonly IItemStore Player;
        public readonly IItemStore Sink;
        public readonly CashAudit Audit;
        private readonly bool _personalCashForBegging;
        private readonly EconomyTuning _tuning;

        public World(bool personalCashForBegging)
            : this(personalCashForBegging, EconomyTuning.Default)
        {
        }

        public World(bool personalCashForBegging, EconomyTuning tuning)
        {
            _personalCashForBegging = personalCashForBegging;
            _tuning = tuning ?? EconomyTuning.Default;
            CityA = new City { Roster = WorldFactory.CityA, Curve = CollapseCurve.None };
            CityB = new City { Roster = WorldFactory.CityB, Curve = CollapseCurve.None };
            Cities = new List<City> { CityA, CityB };
            AllAgents = new List<NpcAgent>(CityA.Roster.People.Count + CityB.Roster.People.Count);

            Player = LabStores.Create("player");
            Sink = LabStores.Create("sink:police");

            Fill(CityA);
            Fill(CityB);
            Audit = new CashAudit(AllAgents, Player, Sink);
        }

        public void AddStartingCash(int dollars)
        {
            if (dollars <= 0)
            {
                return;
            }

            Player.TryAdd(EconomyIds.CurrencyCash, dollars);
        }

        /// <summary>PLAN section 4 daily tick: cash regen and the 3-day template reroll, per city collapse.</summary>
        public void Restock(int day)
        {
            for (int c = 0; c < Cities.Count; c++)
            {
                City city = Cities[c];
                double collapse = city.CollapseAt(day);
                for (int i = 0; i < city.Agents.Count; i++)
                {
                    NpcWallet wallet = city.Agents[i].Wallet;
                    Audit.ExpectCashRegen(ExpectedRegen(wallet, collapse, _tuning));
                    wallet.AdvanceDay(day, collapse);
                }
            }
        }

        private static long ExpectedRegen(NpcWallet wallet, double collapse, EconomyTuning tuning)
        {
            if (collapse >= tuning.RestockCollapseStop || wallet.Cash >= wallet.StartCash)
            {
                return 0;
            }

            long gap = wallet.StartCash - wallet.Cash;
            long gain = (long)Math.Ceiling(gap * tuning.RestockCashFraction);
            return gain > gap ? gap : gain;
        }

        public List<NpcAgent> Traders(City city)
        {
            var traders = new List<NpcAgent>();
            for (int i = 0; i < city.Agents.Count; i++)
            {
                if (city.Agents[i].IsTrader)
                {
                    traders.Add(city.Agents[i]);
                }
            }

            return traders;
        }

        public List<NpcAgent> Civilians(City city)
        {
            var civilians = new List<NpcAgent>();
            for (int i = 0; i < city.Agents.Count; i++)
            {
                if (!city.Agents[i].IsTrader)
                {
                    civilians.Add(city.Agents[i]);
                }
            }

            return civilians;
        }

        private void Fill(City city)
        {
            for (int i = 0; i < city.Roster.People.Count; i++)
            {
                RosterEntry entry = city.Roster.People[i];
                bool traderWallet = entry.IsTrader && !_personalCashForBegging;
                StockTemplate template = entry.IsTrader && !traderWallet
                    ? StockTemplate.Pockets
                    : entry.Template;
                int seed = WalletSeed(entry.PersonId);
                NpcWallet wallet = NpcWallet.Create(
                    entry.WalletKey,
                    entry.ProfileCash,
                    traderWallet,
                    template,
                    seed,
                    0,
                    _tuning,
                    entry.OwnerKey);
                var agent = new NpcAgent
                {
                    Roster = entry,
                    Wallet = wallet,
                    State = NpcSocialState.CreateDefault(NpcKey.Person(entry.PersonId), entry.Person.Profile)
                };
                city.Agents.Add(agent);
                AllAgents.Add(agent);
            }
        }

        public static int WalletSeed(int personId)
        {
            ulong mixed = SocialHash.Seed(0xE1UL, personId);
            return unchecked((int)(mixed & 0x7FFFFFFFUL));
        }
    }
}
