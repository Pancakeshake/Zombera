// Builds the two-city census roster ONCE: nearest 200 people per settlement, occupations, rolls, promotions.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Core.Population;
using Zombera.Economy;
using Zombera.NpcDialogueLab.Lab.Data;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public static class WorldFactory
    {
        public const int PoolSize = 200;
        public const int MinimumTraders = 2;

        public static List<SettlementInfo> Settlements = new List<SettlementInfo>();
        public static CityRoster CityA;
        public static CityRoster CityB;

        public static void Build()
        {
            if (CityA != null)
            {
                return;
            }

            CensusPopulation census = CensusPopulation.Build(LabPaths.HousesPath);
            List<HouseRow> houses = CityHouses.Load(LabPaths.HousesPath);
            Settlements = ReadSettlements();

            var houseCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < houses.Count; i++)
            {
                string id = houses[i].SettlementId ?? string.Empty;
                if (!houseCounts.TryGetValue(id, out int count))
                {
                    count = 0;
                }

                houseCounts[id] = count + 1;
            }

            for (int i = 0; i < Settlements.Count; i++)
            {
                if (houseCounts.TryGetValue(Settlements[i].Id, out int assigned))
                {
                    Settlements[i].AssignedHouses = assigned;
                }
            }

            List<SettlementInfo> ordered = new List<SettlementInfo>(Settlements);
            ordered.Sort(CompareSettlements);
            if (ordered.Count == 0)
            {
                throw new InvalidOperationException("city-houses.json has no settlements.");
            }

            CityA = BuildCity(census, ordered[0], new HashSet<int>());
            if (ordered.Count > 1)
            {
                CityB = BuildCity(census, ordered[1], PersonIds(CityA));
            }
            else
            {
                CityB = new CityRoster { Settlement = ordered[0], TraderCount = 0 };
            }
        }

        public static World NewWorld(bool personalCashForBegging)
        {
            return NewWorld(personalCashForBegging, EconomyTuning.Default);
        }

        public static World NewWorld(bool personalCashForBegging, EconomyTuning tuning)
        {
            Build();
            return new World(personalCashForBegging, tuning);
        }

        private static CityRoster BuildCity(
            CensusPopulation census,
            SettlementInfo settlement,
            HashSet<int> excluded)
        {
            List<CensusPerson> ordered = census.Nearest(
                settlement.CenterX, settlement.CenterZ, census.Persons.Count);
            var people = new List<CensusPerson>(PoolSize);
            for (int i = 0; i < ordered.Count && people.Count < PoolSize; i++)
            {
                CensusPerson person = ordered[i];
                if (excluded.Contains(person.PersonId))
                {
                    continue;
                }

                people.Add(person);
            }

            var roster = new CityRoster { Settlement = settlement };
            for (int i = 0; i < people.Count; i++)
            {
                roster.People.Add(MakeRosterEntry(people[i]));
            }

            roster.TraderCount = CountTraders(roster.People);
            if (roster.TraderCount < MinimumTraders)
            {
                Promote(roster);
            }

            return roster;
        }

        private static RosterEntry MakeRosterEntry(CensusPerson person)
        {
            NpcProfile profile = person.Profile;
            int walletSeed = World.WalletSeed(person.PersonId);
            OccupationTradeProfile trade = OccupationTradeProfile.For(profile.Occupation, walletSeed);
            PersonSkillBlock skills = PersonSkills.Roll(person.PersonId, (int)CensusPopulation.WorldSeed);
            return new RosterEntry
            {
                Person = person,
                PersonId = person.PersonId,
                Negotiation = skills[PersonStatKeys.Negotiation],
                Perception = skills[PersonStatKeys.Perception],
                ProfileCash = profile.Cash < 0 ? 0 : profile.Cash,
                IsTrader = trade.IsTrader,
                Template = trade.Template,
                BaseSpread = trade.BaseSpread,
                OwnerKey = EconomyKeys.PersonOwnerKey(person.PersonId),
                WalletKey = "p:" + person.PersonId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
        }

        private static void Promote(CityRoster roster)
        {
            var candidates = new List<RosterEntry>();
            for (int i = 0; i < roster.People.Count; i++)
            {
                RosterEntry entry = roster.People[i];
                if (!entry.IsTrader && OccupationTradeProfile.IsOwnerOccupation(entry.Person.Profile.Occupation))
                {
                    candidates.Add(entry);
                }
            }

            candidates.Sort(CompareWealth);
            PromoteFrom(candidates, roster);
        }

        private static void PromoteFrom(List<RosterEntry> candidates, CityRoster roster)
        {
            for (int i = 0; i < candidates.Count && roster.TraderCount < MinimumTraders; i++)
            {
                RosterEntry entry = candidates[i];
                OccupationTradeProfile owner = OccupationTradeProfile.ForAuthored(entry.Person.Profile.Occupation);
                entry.IsTrader = true;
                entry.Promoted = true;
                entry.Template = owner.Template;
                entry.BaseSpread = owner.BaseSpread;
                roster.TraderCount++;
                roster.PromotedNames.Add(Describe(entry.Person.Profile));
            }
        }

        private static int CountTraders(List<RosterEntry> people)
        {
            int count = 0;
            for (int i = 0; i < people.Count; i++)
            {
                if (people[i].IsTrader)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CompareWealth(RosterEntry left, RosterEntry right)
        {
            int byCash = right.ProfileCash.CompareTo(left.ProfileCash);
            return byCash != 0 ? byCash : left.PersonId.CompareTo(right.PersonId);
        }

        private static int CompareSettlements(SettlementInfo left, SettlementInfo right)
        {
            int byHouses = right.AssignedHouses.CompareTo(left.AssignedHouses);
            return byHouses != 0 ? byHouses : string.CompareOrdinal(left.Id, right.Id);
        }

        private static HashSet<int> PersonIds(CityRoster roster)
        {
            var ids = new HashSet<int>();
            for (int i = 0; i < roster.People.Count; i++)
            {
                ids.Add(roster.People[i].PersonId);
            }

            return ids;
        }

        private static List<SettlementInfo> ReadSettlements()
        {
            string json = File.ReadAllText(LabPaths.HousesPath);
            SocialJsonValue root = SocialJson.Parse(json);
            SocialJsonValue settlements = root.Get("settlements");
            var list = new List<SettlementInfo>();
            if (settlements == null || settlements.Kind != SocialJsonKind.Array)
            {
                return list;
            }

            for (int i = 0; i < settlements.Count; i++)
            {
                SocialJsonValue node = settlements[i];
                var info = new SettlementInfo
                {
                    Id = node.GetString("id", "site-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    Name = node.GetString("name", "unknown")
                };
                SocialJsonValue center = node.Get("centerXZ");
                if (center != null && center.Kind == SocialJsonKind.Array && center.Count >= 2)
                {
                    info.CenterX = center[0].AsFloat(0f);
                    info.CenterZ = center[1].AsFloat(0f);
                }

                list.Add(info);
            }

            return list;
        }

        public static string Describe(NpcProfile profile)
        {
            return profile.FirstName + " " + profile.LastName + " (" + profile.Occupation + ", $" + profile.Cash + ")";
        }
    }
}
