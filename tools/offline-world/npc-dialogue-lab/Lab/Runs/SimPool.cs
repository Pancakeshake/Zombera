// Shared simulation pool for the economy and recruit runs: 200 census people nearest a fixed point.
using System.Collections.Generic;
using System.IO;
using Zombera.NpcDialogueLab.Lab.Data;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Runs
{
    public sealed class SimPool
    {
        public List<CensusPerson> People;
        public string FixedPointName;
        public double FixedX;
        public double FixedZ;

        public static SimPool Build(LabOptions options)
        {
            CensusPopulation census = CensusPopulation.Build(options.HousesPath);
            string settlementName;
            double[] center = CityHouses.ReadFirstSettlementCenter(options.HousesPath, out settlementName);
            return new SimPool
            {
                People = census.Nearest(center[0], center[1], 200),
                FixedPointName = settlementName,
                FixedX = center[0],
                FixedZ = center[1]
            };
        }

        public static SocialOptionCatalog LoadCatalog()
        {
            return SocialOptionCatalog.Parse(File.ReadAllText(LabPaths.OptionsJson));
        }

        public static SocialCheckContext Context(CensusPerson person, NpcSocialState state, int day, int leadership, int negotiation)
        {
            SocialCheckContext context = SocialCheckContext.Create(person.Profile, state, day)
                .WithTalkerSkills(leadership, negotiation, 1, 1);
            context.Day = day;
            return context;
        }

        public static NpcSocialState[] FreshStates(List<CensusPerson> people)
        {
            var states = new NpcSocialState[people.Count];
            for (int i = 0; i < people.Count; i++)
            {
                states[i] = NpcSocialState.CreateDefault(people[i].Profile.Key, people[i].Profile);
            }

            return states;
        }
    }
}
