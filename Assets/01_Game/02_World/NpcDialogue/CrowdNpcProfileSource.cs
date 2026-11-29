// Scope: the one INpcProfileSource for crowd bodies - p:<PersonId> from the population read model, c:<id>
// generated as a nameless civilian. Unity-free (the population adapter lives beside it) so tests can fake the lookup.
using System;

namespace Zombera.Social
{
    /// <summary>The few population facts a profile needs; the view has no name, age, traits or cash columns.</summary>
    public readonly struct CrowdPersonFacts
    {
        public readonly int PersonId;
        public readonly string CityName;
        public readonly string BodyId;
        public readonly bool IsPolice;
        public readonly int WealthTier;
        public readonly int State;

        public CrowdPersonFacts(int personId, string cityName, string bodyId, bool isPolice, int wealthTier, int state)
        {
            PersonId = personId;
            CityName = cityName;
            BodyId = bodyId;
            IsPolice = isPolice;
            WealthTier = wealthTier;
            State = state;
        }
    }

    /// <summary>Read seam over PopulationService, so a test (or a missing service) never has to build one.</summary>
    public interface ICrowdPersonLookup
    {
        bool TryGetPerson(int personId, out CrowdPersonFacts facts);
    }

    /// <summary>
    ///     Profile source for `p:` (identified population body) and `c:` (anonymous crowd body). It only
    ///     generates; the registry decides when a profile is needed and caches it. PersonId, faction, home,
    ///     wealth and police occupation come from the population read model when it has the record.
    /// </summary>
    public sealed class CrowdNpcProfileSource : INpcProfileSource
    {
        /// <summary>Neutral home for a body with no population record; "somewhere out of town" reads wrong at the panel.</summary>
        public const string NeutralHome = "the city";

        private const int WealthPoor = 10;
        private const int WealthModest = 35;
        private const int WealthComfortable = 60;
        private const int WealthWealthy = 85;

        private readonly NamePoolSet _names;
        private readonly Func<int> _worldSeed;
        private readonly ICrowdPersonLookup _lookup;

        public CrowdNpcProfileSource(NamePoolSet names, Func<int> worldSeed, ICrowdPersonLookup lookup)
        {
            _names = names;
            _worldSeed = worldSeed;
            _lookup = lookup;
        }

        public bool TryGetProfile(in NpcKey key, out NpcProfile profile)
        {
            profile = null;
            if (key.Prefix != NpcKey.PersonPrefix && key.Prefix != NpcKey.CrowdPrefix) return false;

            var isPerson = key.Prefix == NpcKey.PersonPrefix;
            var found = false;
            var facts = default(CrowdPersonFacts);
            if (isPerson)
            {
                var personId = key.NumericId(-1);
                found = personId >= 0 && _lookup != null && _lookup.TryGetPerson(personId, out facts);
            }

            var inputs = new NpcSeedInputs
            {
                Seed = key.SeedFor(_worldSeed != null ? _worldSeed() : 0),
                BodyId = found ? facts.BodyId : null,
                HouseKind = NpcHouseKind.Other,
                Storeys = 0,
                WorkKind = NpcWorkKind.Resident,
                HouseholdSize = 1,
                HomePlace = found && !string.IsNullOrEmpty(facts.CityName) ? facts.CityName : NeutralHome,
                SeedSource = found ? "population" : "crowd",
                PersonId = found ? facts.PersonId : -1,
                NpcKey = key.Format()
            };

            var built = NpcProfileGenerator.Generate(inputs, _names);
            if (built == null) return false;

            built.Key = key;
            built.PersonId = found ? facts.PersonId : -1;
            built.SeedSource = found ? NpcSeedSource.Population : NpcSeedSource.Crowd;
            built.Faction = "civilians";
            if (found && facts.IsPolice) NpcFactionIdentity.StampPoliceOfficer(built);
            else NpcFactionIdentity.StampGeneratedSurvivor(built);
            if (found)
            {
                built.Wealth = WealthForTier(facts.WealthTier);
                if (facts.IsPolice) built.Occupation = "police";
            }
            else
            {
                built.HomePlace = NeutralHome;
            }

            profile = built;
            return true;
        }

        /// <summary>HouseholdWealth tier -> the 0..100 profile wealth scale.</summary>
        public static int WealthForTier(int tier)
        {
            switch (tier)
            {
                case 1: return WealthModest;
                case 2: return WealthComfortable;
                case 3: return WealthWealthy;
                default: return WealthPoor;
            }
        }
    }
}
