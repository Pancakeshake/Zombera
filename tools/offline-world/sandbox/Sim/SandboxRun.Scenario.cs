// SandboxRun.Scenario.cs — the opt-in lab layers that a scenario can switch on: the house adapter and
// player-home monitor, the scenario trigger list, and a forced outbreak origin. Nothing here runs on a
// plain run (no --scenario, no --trace, no --rules), which is what keeps the seed-1 golden unchanged.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    internal sealed partial class SandboxRun
    {
        /// <summary>Builds the house adapter only when something will read it, then claims the home if asked.</summary>
        private void PrepareHouses(SandboxResult result)
        {
            var wanted = _options.ClaimPlayerHome || _options.Trace || _options.Scenario != null ||
                         _options.ResidentSnapshot;
            if (!wanted) return;

            _houses = HouseLab.Build(_cities);

            // The snapshot reads house identity only. Resolving the player home for a snapshot-only run
            // would append the noZombiesNearPlayerHome invariant to summary.json (BuildInvariants), which
            // would diverge from the golden; the home is resolved only for the layers that read it.
            var usesHome = _options.ClaimPlayerHome || _options.Trace || _options.Scenario != null;
            if (!usesHome) return;

            _houses.ChoosePlayerHome(_inputs, _cities);
            if (_houses.PlayerHome == null) return;
            _homeDetail = "0 violations";

            if (!_options.ClaimPlayerHome) return;
            for (var i = 0; i < _cities.Count; i++)
            {
                if (_cities[i].Settlement.Id != _houses.PlayerHome.CityId) continue;
                _houses.ClaimInPopulation(_cities[i]);
                break;
            }
        }

        /// <summary>Checks every turned record against the player home's footprint + radius, on every tick.</summary>
        private void CheckPlayerHome(CityRuntime city, SimClock clock, int day)
        {
            if (_houses?.PlayerHome == null) return;
            if (city.Settlement.Id != _houses.PlayerHome.CityId) return;

            var violations = 0;
            var nearest = float.MaxValue;
            for (var person = 0; person < city.Store.PersonCount; person++)
            {
                if (city.Store.State[person] != (int)PersonState.Turned) continue;
                var x = city.Store.X[person];
                var z = city.Store.Z[person];
                var distance = DistanceToHome(x, z);
                if (distance < nearest) nearest = distance;
                if (!_houses.InsidePlayerHome(x, z, _options.HomeRadiusM)) continue;
                violations++;
            }

            if (violations == 0) return;
            _homeViolationTicks++;
            if (_homeFirstTick < 0) _homeFirstTick = clock.Tick;
            if (violations <= _homeMaxViolations) return;

            _homeMaxViolations = violations;
            _homeDetail = "first failing tick " + _homeFirstTick + " (day " + day + "), " +
                          violations + " turned records inside the footprint + " +
                          _options.HomeRadiusM.ToString("0.#") + " m, nearest turned record " +
                          nearest.ToString("0.00") + " m from the footprint edge";
        }

        /// <summary>Approximate footprint-edge distance, for the detail line only.</summary>
        private float DistanceToHome(float x, float z)
        {
            var house = _houses.PlayerHome;
            var dx = MathF.Max(MathF.Abs(x - house.X) - house.FootprintX * 0.5f, 0f);
            var dz = MathF.Max(MathF.Abs(z - house.Z) - house.FootprintZ * 0.5f, 0f);
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        private void PrepareTriggers()
        {
            _triggerCursor = 0;
            if (_options.Scenario == null) return;

            var origin = _options.Scenario.Overrides?.OutbreakOrigin;
            if (origin == null) return;

            _options.Scenario.Events ??= new List<ScenarioTrigger>();
            _options.Scenario.Events.Insert(0, new ScenarioTrigger
            {
                AtDay = _options.Scenario.Overrides.ForceDay ?? _outbreakStartDay,
                Kind = "forceOutbreak",
                Args = new TriggerArgs { City = origin.City, X = origin.X, Z = origin.Z }
            });
        }

        /// <summary>Fires every trigger whose tick/day has arrived. Order is the scenario file's order.</summary>
        private void RunTriggers(SimClock clock, int day, SandboxResult result)
        {
            if (_options.Scenario == null) return;
            var triggers = _options.Scenario.Events;
            if (triggers == null) return;

            while (_triggerCursor < triggers.Count)
            {
                var trigger = triggers[_triggerCursor];
                if (!IsDue(trigger, clock.Tick, day, out var due)) return;
                if (due) Fire(trigger, clock, day, result);
                _triggerCursor++;
            }
        }

        private static bool IsDue(ScenarioTrigger trigger, int tick, int day, out bool due)
        {
            due = false;
            if (trigger.AtTick.HasValue)
            {
                if (tick < trigger.AtTick.Value) return false;
                due = tick == trigger.AtTick.Value;
                return true;
            }

            if (!trigger.AtDay.HasValue)
            {
                due = true;
                return true;
            }

            if (day < trigger.AtDay.Value) return false;
            due = true;
            return true;
        }

        private void Fire(ScenarioTrigger trigger, SimClock clock, int day, SandboxResult result)
        {
            result.TriggeredEvents++;
            var args = trigger.Args;
            var city = args?.City == null ? _cities[0] : FindCity(args.City);
            if (city == null) throw new InvalidOperationException("scenario trigger names unknown city '" +
                                                                 args.City + "'");

            if (string.Equals(trigger.Kind, "forceOutbreak", StringComparison.OrdinalIgnoreCase))
            {
                var x = args?.X ?? city.Settlement.CenterX;
                var z = args?.Z ?? city.Settlement.CenterZ;
                var forced = ForceOutbreak(city, x, z);
                if (forced.PersonId < 0) return;

                var time = EventTrace.Time(clock.DayFraction);
                _trace?.Add(new SimEvent
                {
                    Tick = clock.Tick, Day = day, Time = time, City = city.Settlement.Id,
                    PersonId = forced.PersonId, HouseId = -1, Kind = "trigger",
                    Cause = "forceOutbreak", X = forced.X, Z = forced.Z
                });
                _trace?.Add(new SimEvent
                {
                    Tick = clock.Tick, Day = day, Time = time, City = city.Settlement.Id,
                    PersonId = forced.PersonId, HouseId = -1, Kind = "turn",
                    Cause = "forced-origin", X = forced.X, Z = forced.Z
                });
                _trace?.Add(new SimEvent
                {
                    Tick = clock.Tick, Day = day, Time = time, City = city.Settlement.Id,
                    PersonId = forced.PersonId, HouseId = -1, Kind = "spawn",
                    Cause = "turn", X = forced.X, Z = forced.Z
                });
                return;
            }

            if (string.Equals(trigger.Kind, "forceDay", StringComparison.OrdinalIgnoreCase))
            {
                _options.DayShift = (args?.Day ?? day) - clock.Day;
            }
        }

        /// <summary>
        ///     Forces an outbreak origin: the alive record nearest the point becomes a turned zombie at its
        ///     own recorded position, and the product's cell index is rebuilt. A forced record is advanced
        ///     directly because OutbreakStep's infect primitive is private (see PHASE1 "Needs Assets"); the
        ///     record's state is the same one the model's own transition would have produced.
        /// </summary>
        private static (int PersonId, float X, float Z) ForceOutbreak(CityRuntime city, float x, float z)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var person = 0; person < city.Store.PersonCount; person++)
            {
                if (city.Store.State[person] != (int)PersonState.Alive) continue;
                var dx = city.Store.X[person] - x;
                var dz = city.Store.Z[person] - z;
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = person;
            }

            if (best < 0) return (-1, x, z);
            city.Store.State[best] = (int)PersonState.Turned;
            city.Outbreak.Index.Rebuild(city.Store);
            city.Outbreak.TurnedTotal++;
            return (city.Store.PersonId[best], city.Store.X[best], city.Store.Z[best]);
        }

        private CityRuntime FindCity(string id)
        {
            for (var i = 0; i < _cities.Count; i++)
            {
                if (string.Equals(_cities[i].Settlement.Id, id, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(_cities[i].Settlement.Name, id, StringComparison.OrdinalIgnoreCase))
                    return _cities[i];
            }

            return null;
        }

        /// <summary>Writes the effective scenario switches into the run folder, so a run is self-describing.</summary>
        private void WriteScenarioInputs(SandboxResult result)
        {
            if (_options.Scenario == null) return;
            var payload = new
            {
                name = _options.Scenario.Name,
                seed = _options.Seed,
                days = _options.Days,
                cities = _options.Scenario.Cities,
                rulesTurning = _options.RulesTurning,
                trace = _options.Trace,
                claimPlayerHome = _options.ClaimPlayerHome,
                homeRadiusM = _options.HomeRadiusM,
                dayShift = _options.DayShift,
                playerHome = _houses?.PlayerHome == null ? null : new
                {
                    id = _houses.PlayerHome.Id,
                    city = _houses.PlayerHome.CityId,
                    x = _houses.PlayerHome.X,
                    z = _houses.PlayerHome.Z,
                    archetype = _houses.PlayerHome.Archetype
                },
                triggeredEvents = result.TriggeredEvents
            };
            var path = Path.Combine(_options.OutDir, "scenario-inputs.json");
            File.WriteAllText(path, JsonSerializer.Serialize(payload, JsonOptions()) + "\n",
                new UTF8Encoding(false));
        }
    }
}
