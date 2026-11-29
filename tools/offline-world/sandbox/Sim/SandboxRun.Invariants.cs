// SandboxRun.Invariants.cs — the runtime invariant suite. Split out of SandboxRun.cs so the tick loop
// stays readable and both files stay well under the 500-line limit.

using System.Collections.Generic;
using Zombera.Sandbox.Metrics;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    internal sealed partial class SandboxRun
    {
        private List<InvariantResult> BuildInvariants(SandboxResult result)
        {
            var list = new List<InvariantResult>
            {
                Invariant("population_conserved", _conservationBreaks == 0,
                    _conservationChecks + " city-ticks checked, " + _conservationBreaks + " imbalances, " +
                    TotalPersons() + " records across " + _cities.Count + " cities"),
                Invariant("every_house_has_household", CountHomesMissing() == 0,
                    CountResidential() + " residential houses, " + CountHomesMissing() +
                    " without a household (" + CountOwned() + " owned excluded)"),
                Invariant("no_infection_before_outbreak_day", _maxBeforeOutbreak == 0,
                    "max infected+collapsed+turned+dead before day " + _outbreakStartDay + " = " +
                    _maxBeforeOutbreak),
                Invariant("no_double_count_daytime", CheckRecordIdentity() == 0,
                    CheckRecordIdentity() + " cities with a non-resident record or duplicate person id; " +
                    TotalPersons() + " records, all Resident"),
                Invariant("outbreak_progress_saturated", AllSaturated(),
                    "all " + _cities.Count + " cities at OutbreakGate progress 1 at end of day " + _options.Days),
                Invariant("full_outbreak_by_day7", EverInfectedShare() >= FullOutbreakThreshold,
                    "ever-infected share of non-barricaded residents = " +
                    TickMetrics.F(EverInfectedShare(), 3) + " (threshold " +
                    TickMetrics.F(FullOutbreakThreshold, 2) + ")"),
                Invariant("barricades_some_survive", TotalShelteringAtDay7() > 0,
                    TotalShelteringAtDay7() + " barricaded residents still sheltering on day " + _options.Days),
                Invariant("frames_one_per_hour", result.FrameCount == _options.Days * 24,
                    result.FrameCount + " frames written for " + _options.Days + " days = " + _options.Days * 24 +
                    " in-game hours"),
                Invariant("front_bounded", _badFrontSamples == 0,
                    _badFrontSamples + " bad front samples, max front radius " +
                    TickMetrics.F(_maxFrontRadius, 1) + " m")
            };

            if (_houses?.PlayerHome != null)
            {
                list.Add(Invariant("noZombiesNearPlayerHome", _homeMaxViolations == 0,
                    "player home " + _houses.PlayerHome.Id + " (" + _houses.PlayerHome.CityId + "), radius " +
                    TickMetrics.F(_options.HomeRadiusM, 1) + " m: " + _homeDetail));
            }

            return list;
        }

        private static InvariantResult Invariant(string id, bool passed, string detail)
        {
            return new InvariantResult { Id = id, Passed = passed, Detail = detail };
        }

        private int CountHomesMissing()
        {
            var missing = 0;
            var homed = new List<bool>();
            foreach (var city in _cities)
            {
                homed.Clear();
                for (var i = 0; i < city.Houses; i++) homed.Add(false);
                for (var h = 0; h < city.Store.HouseholdCount; h++)
                {
                    var house = city.Store.HouseholdHouseId[h];
                    if (house >= 0 && house < homed.Count) homed[house] = true;
                }

                for (var i = 0; i < city.Houses; i++)
                    if (city.Definition.Houses[i].Residential && !homed[i]) missing++;
            }

            return missing;
        }

        private int CountResidential()
        {
            var count = 0;
            foreach (var city in _cities)
                foreach (var house in city.Definition.Houses)
                    if (house.Residential) count++;
            return count;
        }

        private int CountOwned()
        {
            var count = 0;
            foreach (var city in _cities)
                foreach (var house in city.Definition.Houses)
                    if (house.OwnedByPlayer && house.Residential) count++;
            return count;
        }

        private int CheckRecordIdentity()
        {
            var bad = 0;
            foreach (var city in _cities)
            {
                var residents = city.Store.CountFlag((int)PersonFlags.Resident);
                var unique = true;
                for (var i = 0; i < city.Store.PersonCount; i++)
                    if (city.Store.PersonId[i] != i) unique = false;
                if (residents != city.Store.PersonCount || !unique) bad++;
            }

            return bad;
        }

        private bool AllSaturated()
        {
            foreach (var city in _cities)
                if (city.Outbreak.LastProgress < 1f) return false;
            return true;
        }

        private double EverInfectedShare()
        {
            double infected = 0;
            double candidates = 0;
            foreach (var city in _cities)
            {
                infected += city.Store.CountEverInfectedRegular();
                candidates += city.Store.PersonCount - city.Store.CountFlag((int)PersonFlags.Barricaded);
            }

            return candidates <= 0 ? 0 : infected / candidates;
        }

        private int TotalShelteringAtDay7()
        {
            var total = 0;
            foreach (var city in _cities)
            {
                city.Store.CollectStateCounts(_counts);
                total += _counts[(int)PersonState.Sheltering];
            }

            return total;
        }
    }
}
