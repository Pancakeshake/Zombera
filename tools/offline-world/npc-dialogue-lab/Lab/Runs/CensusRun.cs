// Run (a) census: 1-2 residents per live house, then counts, wealth, cash, traits, names and adult checks.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.NpcDialogueLab.Lab.Data;
using Zombera.NpcDialogueLab.Lab.Render;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Runs
{
    public sealed class CensusResult
    {
        public int PersonCount;
        public int OneResidentHouses;
        public int TwoResidentHouses;
        public SortedDictionary<string, int> HousesByKind = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public SortedDictionary<string, SortedDictionary<string, int>> Occupations = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
        public int[] WealthBins = new int[10];
        public int WealthAtClamp;
        public int CashP10;
        public int CashP50;
        public int CashP90;
        public double CashMean;
        public int[] TraitCounts = new int[TraitTable.TraitCount];
        public int ExclusivePairViolations;
        public int MinAge = int.MaxValue;
        public int MaxAge;
        public int DistinctFullNames;
        public string MostCommonFullName = string.Empty;
        public int MostCommonFullNameCount;
        public int RomanceOpenCount;

        // P0d F4/F5 targets: unemployment among residential residents and wealth saturation.
        public int ResidentialResidents;
        public int ResidentialUnemployed;
        public int ResidentialRetired;
        public int ResidentialAge62Plus;
    }

    public static class CensusRun
    {
        /// <summary>P0d F4: unemployed share of residential residents must stay at or below this.</summary>
        public const int UnemployedMaxPercent = 12;

        /// <summary>P0d F5: persons pinned on WealthMax must stay at or below this share.</summary>
        public const int WealthAtMaxMaxPercent = 3;

        /// <summary>Trait flag band around the 15% three-of-twenty baseline (P0d F7).</summary>
        public const int TraitLowPercent = 10;
        public const int TraitHighPercent = 20;

        public static readonly string[] KindOrder =
        {
            "Residential", "Apartment", "Commercial", "Industrial", "CityCore", "Civic", "Other"
        };

        public static string Execute(LabOptions options)
        {
            CensusPopulation census = CensusPopulation.Build(options.HousesPath);
            CensusResult result = Analyse(census);

            string jsonPath = Path.Combine(options.OutDir, "census.json");
            File.WriteAllText(jsonPath, CensusJson(census, result));
            CensusChart.Draw(census, result, Path.Combine(options.OutDir, "census.png"));
            return result.PersonCount + " persons over " + census.Houses.Count + " houses -> " + jsonPath;
        }

        public static CensusResult Analyse(CensusPopulation census)
        {
            var result = new CensusResult { PersonCount = census.Persons.Count };
            var cashValues = new List<int>(result.PersonCount);
            var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var residentsPerHouse = new Dictionary<int, int>();

            for (int i = 0; i < census.Persons.Count; i++)
            {
                CensusPerson person = census.Persons[i];
                NpcProfile profile = person.Profile;
                AccumulateKind(result, person.Kind, profile.Occupation);
                AccumulateResidentialOccupation(result, person.Kind, profile);
                result.WealthBins[Math.Min(9, profile.Wealth / 10)]++;
                if (profile.Wealth >= SocialTuning.WealthMax)
                {
                    result.WealthAtClamp++;
                }
                cashValues.Add(profile.Cash);
                AccumulateTraits(result, profile);
                AccumulateAge(result, profile.Age);
                AccumulateName(result, nameCounts, profile);
                residentsPerHouse[person.HouseIndex] = CountOf(residentsPerHouse, person.HouseIndex) + 1;
                if (profile.RomanceOpen)
                {
                    result.RomanceOpenCount++;
                }
            }

            FinishNames(result, nameCounts);
            FinishCash(result, cashValues);
            FinishHouses(result, residentsPerHouse, census);
            return result;
        }

        private static void AccumulateKind(CensusResult result, NpcHouseKind kind, string occupation)
        {
            string kindName = kind.ToString();
            SortedDictionary<string, int> occupations;
            if (!result.Occupations.TryGetValue(kindName, out occupations))
            {
                occupations = new SortedDictionary<string, int>(StringComparer.Ordinal);
                result.Occupations[kindName] = occupations;
            }

            occupations[occupation] = CountOf(occupations, occupation) + 1;
        }

        private static void AccumulateTraits(CensusResult result, NpcProfile profile)
        {
            int mask = TraitTable.MaskOf(profile.Traits);
            for (int trait = 0; trait < TraitTable.TraitCount; trait++)
            {
                if (TraitTable.Has(mask, trait))
                {
                    result.TraitCounts[trait]++;
                }
            }

            if (TraitTable.HasExclusivePair(mask))
            {
                result.ExclusivePairViolations++;
            }
        }

        private static void AccumulateResidentialOccupation(CensusResult result, NpcHouseKind kind, NpcProfile profile)
        {
            if (kind != NpcHouseKind.Residential && kind != NpcHouseKind.Apartment)
            {
                return;
            }

            result.ResidentialResidents++;
            if (string.Equals(profile.Occupation, OccupationCatalog.Unemployed.Name, StringComparison.Ordinal))
            {
                result.ResidentialUnemployed++;
            }

            if (string.Equals(profile.Occupation, OccupationCatalog.Retired.Name, StringComparison.Ordinal))
            {
                result.ResidentialRetired++;
            }

            if (profile.Age >= SocialTuning.RetirementAge)
            {
                result.ResidentialAge62Plus++;
            }
        }

        private static void AccumulateAge(CensusResult result, int age)
        {
            if (age < result.MinAge)
            {
                result.MinAge = age;
            }

            if (age > result.MaxAge)
            {
                result.MaxAge = age;
            }
        }

        private static void AccumulateName(CensusResult result, Dictionary<string, int> nameCounts, NpcProfile profile)
        {
            string fullName = profile.FirstName + " " + profile.LastName;
            int count = CountOf(nameCounts, fullName) + 1;
            nameCounts[fullName] = count;
            if (count > result.MostCommonFullNameCount)
            {
                result.MostCommonFullNameCount = count;
                result.MostCommonFullName = fullName;
            }
        }

        private static void FinishNames(CensusResult result, Dictionary<string, int> nameCounts)
        {
            result.DistinctFullNames = nameCounts.Count;
        }

        private static void FinishCash(CensusResult result, List<int> cashValues)
        {
            int[] sorted = Stats.Sorted(cashValues);
            result.CashP10 = Stats.Percentile(sorted, 10);
            result.CashP50 = Stats.Percentile(sorted, 50);
            result.CashP90 = Stats.Percentile(sorted, 90);
            result.CashMean = Stats.Mean(cashValues);
        }

        private static void FinishHouses(CensusResult result, Dictionary<int, int> residentsPerHouse, CensusPopulation census)
        {
            for (int i = 0; i < census.Houses.Count; i++)
            {
                string kindName = census.Houses[i].Kind.ToString();
                result.HousesByKind[kindName] = CountOf(result.HousesByKind, kindName) + 1;
            }

            foreach (KeyValuePair<int, int> pair in residentsPerHouse)
            {
                if (pair.Value == 1)
                {
                    result.OneResidentHouses++;
                }
                else
                {
                    result.TwoResidentHouses++;
                }
            }

            if (result.MinAge == int.MaxValue)
            {
                result.MinAge = 0;
            }
        }

        private static int CountOf<TKey>(Dictionary<TKey, int> counts, TKey key)
        {
            int value;
            return counts.TryGetValue(key, out value) ? value : 0;
        }

        private static int CountOf(SortedDictionary<string, int> counts, string key)
        {
            int value;
            return counts.TryGetValue(key, out value) ? value : 0;
        }

        public static string CensusJson(CensusPopulation census, CensusResult result)
        {
            var json = new JsonOut();
            json.BeginObject();
            json.Name("run").Str("census");
            json.Name("input").Str("city-houses.json");
            json.Name("worldSeed").Int((int)CensusPopulation.WorldSeed);
            json.Name("houses").Int(census.Houses.Count);
            json.Name("persons").Int(result.PersonCount);
            json.Name("oneResidentHouses").Int(result.OneResidentHouses);
            json.Name("twoResidentHouses").Int(result.TwoResidentHouses);
            WriteMapping(json);
            WriteOccupations(json, result);
            WriteWealth(json, result);
            WriteCash(json, result);
            WriteResidentialOccupations(json, result);
            WriteTraits(json, result);
            WriteChecks(json, result);
            json.EndObject();
            return json.Finish();
        }

        private static void WriteMapping(JsonOut json)
        {
            json.Name("archetypePrefixToKind").Str(CityHouses.MappingNote);
            json.Name("kindOrder").BeginArray();
            for (int i = 0; i < KindOrder.Length; i++)
            {
                json.Str(KindOrder[i]);
            }

            json.EndArray();
        }

        private static void WriteOccupations(JsonOut json, CensusResult result)
        {
            json.Name("houseCountsByKind").BeginObject();
            for (int i = 0; i < KindOrder.Length; i++)
            {
                string kind = KindOrder[i];
                json.Name(kind).Int(CountOf(result.HousesByKind, kind));
            }

            json.EndObject();
            json.Name("occupationCountsByHouseKind").BeginObject();
            for (int i = 0; i < KindOrder.Length; i++)
            {
                WriteOccupationKind(json, result, KindOrder[i]);
            }

            json.EndObject();
        }

        private static void WriteOccupationKind(JsonOut json, CensusResult result, string kind)
        {
            json.Name(kind).BeginObject();
            SortedDictionary<string, int> occupations;
            if (result.Occupations.TryGetValue(kind, out occupations))
            {
                foreach (KeyValuePair<string, int> pair in occupations)
                {
                    json.Name(pair.Key).Int(pair.Value);
                }
            }

            json.EndObject();
        }

        private static void WriteWealth(JsonOut json, CensusResult result)
        {
            json.Name("wealthHistogram").BeginObject();
            json.Name("binWidth").Int(10);
            json.Name("atClamp").Int(result.WealthAtClamp);
            json.Name("bins").BeginArray();
            for (int i = 0; i < result.WealthBins.Length; i++)
            {
                json.BeginObject();
                json.Name("lo").Int(i * 10);
                json.Name("hi").Int(i == result.WealthBins.Length - 1 ? 100 : i * 10 + 9);
                json.Name("count").Int(result.WealthBins[i]);
                json.EndObject();
            }

            json.EndArray();
            json.EndObject();
        }

        private static void WriteCash(JsonOut json, CensusResult result)
        {
            json.Name("cash").BeginObject();
            json.Name("p10").Int(result.CashP10);
            json.Name("p50").Int(result.CashP50);
            json.Name("p90").Int(result.CashP90);
            json.Name("mean").Double(result.CashMean, "0.##");
            json.EndObject();
        }

        private static void WriteTraits(JsonOut json, CensusResult result)
        {
            json.Name("traitFrequencies").BeginArray();
            int flagged = 0;
            for (int i = 0; i < TraitTable.TraitCount; i++)
            {
                int count = result.TraitCounts[i];
                string flag = TraitFlag(count, result.PersonCount);
                if (!string.Equals(flag, "ok", StringComparison.Ordinal))
                {
                    flagged++;
                }

                json.BeginObject();
                json.Name("trait").Str(TraitTable.NameOf(i));
                json.Name("count").Int(count);
                json.Name("percent").Double(100.0 * count / result.PersonCount, "0.###");
                json.Name("flag").Str(flag);
                json.EndObject();
            }

            json.EndArray();
            json.Name("traitFlagCount").Int(flagged);
            json.Name("exclusivePairViolations").Int(result.ExclusivePairViolations);
        }

        /// <summary>
        /// Trait band (P0d F7). Three of twenty picks put the expected share at 15%, so the flag band is relative
        /// to that baseline: below 10% or above 20% is a deviation, not the old absolute 2%/10% band.
        /// </summary>
        public static string TraitFlag(int count, int personCount)
        {
            if (count * 100 < TraitLowPercent * personCount)
            {
                return "low";
            }

            return count * 100 > TraitHighPercent * personCount ? "high" : "ok";
        }

        private static void WriteResidentialOccupations(JsonOut json, CensusResult result)
        {
            json.Name("residentialOccupations").BeginObject();
            json.Name("residents").Int(result.ResidentialResidents);
            json.Name("unemployed").Int(result.ResidentialUnemployed);
            json.Name("unemployedShare").Double(Stats.Share(result.ResidentialUnemployed, result.ResidentialResidents), "0.######");
            json.Name("retired").Int(result.ResidentialRetired);
            json.Name("retiredShare").Double(Stats.Share(result.ResidentialRetired, result.ResidentialResidents), "0.######");
            json.Name("age62Plus").Int(result.ResidentialAge62Plus);
            json.Name("age62PlusShare").Double(Stats.Share(result.ResidentialAge62Plus, result.ResidentialResidents), "0.######");
            json.EndObject();
        }

        private static void WriteChecks(JsonOut json, CensusResult result)
        {
            json.Name("ages").BeginObject();
            json.Name("min").Int(result.MinAge);
            json.Name("max").Int(result.MaxAge);
            json.Name("under18").Int(result.MinAge < SocialTuning.MinProfileAge ? 1 : 0);
            json.EndObject();
            json.Name("fullNames").BeginObject();
            json.Name("distinct").Int(result.DistinctFullNames);
            json.Name("collisionRate").Double(Stats.Share(result.PersonCount - result.DistinctFullNames, result.PersonCount), "0.######");
            json.Name("mostCommon").Str(result.MostCommonFullName);
            json.Name("mostCommonCount").Int(result.MostCommonFullNameCount);
            json.EndObject();
            json.Name("romanceOpenShare").Double(Stats.Share(result.RomanceOpenCount, result.PersonCount), "0.######");
            json.Name("checks").BeginArray();
            WriteCheck(json, "adultFloor", result.MinAge >= SocialTuning.MinProfileAge ? "PASS" : "FAIL");
            WriteCheck(json, "exclusivePairs", result.ExclusivePairViolations == 0 ? "PASS" : "FAIL");
            WriteCheck(json, "unemployment",
                result.ResidentialUnemployed * 100 <= UnemployedMaxPercent * result.ResidentialResidents ? "PASS" : "FAIL");
            WriteCheck(json, "wealthAtMax", result.WealthAtClamp * 100 <= WealthAtMaxMaxPercent * result.PersonCount ? "PASS" : "FAIL");
            WriteCheck(json, "wealthBins", HasEmptyInteriorBin(result) ? "FAIL" : "PASS");
            json.EndArray();
        }

        private static bool HasEmptyInteriorBin(CensusResult result)
        {
            for (int bin = 1; bin < result.WealthBins.Length - 1; bin++)
            {
                if (result.WealthBins[bin] == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void WriteCheck(JsonOut json, string name, string verdict)
        {
            json.BeginObject();
            json.Name("name").Str(name);
            json.Name("value").Str(verdict);
            json.EndObject();
        }
    }
}
