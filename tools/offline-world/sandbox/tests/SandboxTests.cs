// SandboxTests.cs — pure-logic self checks (`Run-Sandbox.ps1 --selftest`). The second test re-runs the
// exact 40-house fixture from PLAN's probe against the linked model, so a behaviour change in the shipped
// population files fails here before it can move a golden number.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Zombera.Sandbox.Inputs;
using Zombera.Sandbox.Metrics;
using Zombera.Sandbox.Sim;
using Zombera.Sandbox.World;
using Zombera.World.Population;

namespace Zombera.Sandbox.Tests
{
    internal static class SandboxTests
    {
        public static int RunAll()
        {
            var failures = 0;
            failures += Check("city_seed_frozen", CitySeedFrozen);
            failures += Check("probe_40_house_fixture", ProbeFixture);
            failures += Check("walk_grid_astar_and_los", WalkGridAStarAndLos);
            failures += Check("metrics_line_stable", MetricsLineStable);
            failures += Check("population_conserved_fixture", PopulationConservedFixture);
            failures += Check("turning_policy_matches_default", TurningPolicyMatchesDefault);
            failures += Check("turn_rules_and_scheduler", TurnRulesAndScheduler);
            failures += Check("house_footprint_contains", HouseFootprintContains);
            failures += Check("position_frame_capture", PositionFrameCapture);
            Console.WriteLine(failures == 0 ? "selftest: 9/9 passed" : "selftest: " + failures + " failed");
            return failures == 0 ? 0 : 1;
        }

        private static string PositionFrameCapture()
        {
            var store = new PopulationStore();
            store.AddPerson(7, 0, 0, 0, (int)PersonState.Infected, 0, 10.5f, -3.25f, 0, 0);
            var clock = new SimClock();
            clock.Advance();
            using var stream = new MemoryStream();
            PositionFrames.Write(stream, store, "site-1", clock, 3);
            var bytes = stream.ToArray();
            if (bytes[^1] != (byte)'\n') return "frame is missing its line delimiter";
            using var document = JsonDocument.Parse(bytes);
            var frame = document.RootElement;
            if (frame.GetProperty("tick").GetInt32() != clock.Tick ||
                frame.GetProperty("day").GetInt32() != 4 ||
                frame.GetProperty("fraction").GetSingle() != clock.DayFraction ||
                frame.GetProperty("city").GetString() != "site-1") return "frame header differs";
            var people = frame.GetProperty("people");
            if (people.GetArrayLength() != 1) return "expected one population record";
            var person = people[0];
            return person[0].GetInt32() == 7 && person[1].GetSingle() == 10.5f &&
                   person[2].GetSingle() == -3.25f && person[3].GetInt32() == (int)PersonState.Infected
                ? null : "record ID, position or state differs";
        }

        /// <summary>
        ///     The linked CollapseBudget/CollapsePicker pair must reproduce the shipped default policy
        ///     exactly; that is what lets the turning policy be enabled without changing the golden, and it
        ///     is the proof that this brief's policy wiring is an adapter, not a new rule.
        /// </summary>
        private static string TurningPolicyMatchesDefault()
        {
            var linked = new TurningSeedingPolicy();
            var shipped = DefaultOutbreakSeedingPolicy.Instance;
            foreach (var phase in new[]
                     {
                         Zombera.Systems.OutbreakPhase.Dormant, Zombera.Systems.OutbreakPhase.Incipient,
                         Zombera.Systems.OutbreakPhase.Escalating, Zombera.Systems.OutbreakPhase.Saturated
                     })
            {
                var a = linked.FractionForPhase(phase, 0.02f, 0.4f, 0.4f);
                var b = shipped.FractionForPhase(phase, 0.02f, 0.4f, 0.4f);
                if (a != b) return "fraction " + phase + ": " + a + " vs " + b;

                for (var count = 1; count <= 64; count++)
                {
                    for (var step = 0; step <= 100; step++)
                    {
                        var roll = step / 100.0;
                        var x = linked.PickCellCandidate(count, (int)phase, roll);
                        var y = shipped.PickCellCandidate(count, (int)phase, roll);
                        if (x != y) return "pick count=" + count + " roll=" + roll + ": " + x + " vs " + y;
                    }
                }
            }

            for (var live = 0; live <= 400; live += 37)
            for (var done = 0; done <= 20; done += 3)
            {
                var a = linked.Owed(live, 0.4f, 1f, 0.5f, done);
                var b = shipped.Owed(live, 0.4f, 1f, 0.5f, done);
                if (a != b) return "owed live=" + live + " done=" + done + ": " + a + " vs " + b;
            }

            return null;
        }

        private static string TurnRulesAndScheduler()
        {
            if (Zombera.AI.Turning.TurnRules.RoleTurns(Zombera.Characters.UnitRole.Zombie, false))
                return "a zombie must never turn";
            if (!Zombera.AI.Turning.TurnRules.RoleTurns(Zombera.Characters.UnitRole.Survivor, false))
                return "a survivor must turn";
            if (Zombera.AI.Turning.TurnRules.RoleTurns(Zombera.Characters.UnitRole.Player, false))
                return "the player must not turn unless enabled";

            var first = Zombera.AI.Turning.TurnRules.DelaySeconds("city:person-7", 99, 5f, 30f);
            var second = Zombera.AI.Turning.TurnRules.DelaySeconds("city:person-7", 99, 5f, 30f);
            if (first != second) return "DelaySeconds is not deterministic";
            if (first < 5f || first > 30f) return "delay outside [5,30]: " + first;

            var scheduler = new Zombera.AI.Turning.TurnScheduler(4);
            var pending = new List<Zombera.AI.Turning.PendingTurn>();
            if (!scheduler.Schedule(new Zombera.AI.Turning.PendingTurn("b", 2d, default, 0f, string.Empty, 2)))
                return "schedule b failed";
            if (!scheduler.Schedule(new Zombera.AI.Turning.PendingTurn("a", 1d, default, 0f, string.Empty, 1)))
                return "schedule a failed";
            if (scheduler.Schedule(new Zombera.AI.Turning.PendingTurn("a", 2d, default, 0f, string.Empty, 1)))
                return "a duplicate turn was accepted";
            if (scheduler.CollectDue(1.5d, pending) != 1) return "only turn a is due at 1.5 s";
            if (pending[0].PersonId != 1) return "wrong due turn collected";
            if (scheduler.CollectDue(5d, pending) != 1) return "turn b should be due at 5 s";
            if (scheduler.Schedule(new Zombera.AI.Turning.PendingTurn("a", 9d, default, 0f, string.Empty, 1)))
                return "an already-turned unit was rescheduled";
            return null;
        }

        private static string HouseFootprintContains()
        {
            var record = new HouseRecord
            {
                Id = "house-1", Archetype = "Residential_House_10x6", Kind = HouseKind.Residential,
                X = 100f, Z = 200f, YawDegrees = 0f, FootprintX = 10f, FootprintZ = 6f, Storeys = 1
            };
            var house = new LabHouse(1, 0, "site-1", in record);
            if (house.DoorCount != 1) return "door count " + house.DoorCount;
            if (!house.ContainsXZ(104.9f, 202.9f, 0f)) return "inside point rejected";
            if (house.ContainsXZ(105.1f, 200f, 0f)) return "outside point accepted";
            if (!house.ContainsXZ(108f, 200f, 3f)) return "margin not honoured";
            if (house.ContainsXZ(113.1f, 200f, 3f)) return "point beyond the margin accepted";

            // A 90 degree yaw swaps the two half extents.
            record.YawDegrees = 90f;
            var turned = new LabHouse(2, 0, "site-1", in record);
            if (!turned.ContainsXZ(102.9f, 204.9f, 0f)) return "yawed point rejected";
            if (turned.ContainsXZ(106f, 200f, 0f)) return "yawed point accepted outside the rotated rect";
            return null;
        }

        private static int Check(string name, Func<string> test)
        {
            try
            {
                var error = test();
                if (error == null)
                {
                    Console.WriteLine("PASS " + name);
                    return 0;
                }

                Console.WriteLine("FAIL " + name + ": " + error);
                return 1;
            }
            catch (Exception exception)
            {
                Console.WriteLine("FAIL " + name + ": " + exception.Message);
                return 1;
            }
        }

        private static string CitySeedFrozen()
        {
            var expected = new Dictionary<string, int>
            {
                { "site-14078121983632761785", 748885513 },
                { "site-2656457244133001019", 56348139 },
                { "site-5375422590229010253", 1749952808 },
                { "site-4754570024090349482", 565026449 }
            };
            foreach (var pair in expected)
            {
                var actual = CityHouses.CitySeed(1, pair.Key);
                if (actual != pair.Value) return pair.Key + " = " + actual + ", expected " + pair.Value;
            }

            return null;
        }

        private static string ProbeFixture()
        {
            var fixture = BuildProbeFixture();
            var counts = new int[PopulationStates.Count];
            var now = 0f;
            for (var tick = 0; tick < 7 * 120; tick++)
            {
                now += OutbreakStep.TickSeconds;
                fixture.Step.Step(1 + tick / 120, tick % 120 / (float)120, now);
                if (tick % 120 != 119) continue;
                fixture.Store.CollectStateCounts(counts);
                if (tick == 7 * 120 - 1)
                {
                    if (counts[(int)PersonState.Turned] != 103) return "day7 turned " + counts[(int)PersonState.Turned];
                    if (counts[(int)PersonState.Dead] != 4) return "day7 dead " + counts[(int)PersonState.Dead];
                    if (counts[(int)PersonState.Alive] != 10) return "day7 alive " + counts[(int)PersonState.Alive];
                }
            }

            if (fixture.Generation.Persons != 119) return "persons " + fixture.Generation.Persons;
            if (fixture.Step.SeededTotal != 72) return "seeded " + fixture.Step.SeededTotal;
            if (fixture.Step.TurnedTotal != 107) return "turnedTotal " + fixture.Step.TurnedTotal;
            if (fixture.Step.DeadTotal != 4) return "deadTotal " + fixture.Step.DeadTotal;
            if (fixture.Step.LastProgress < 0.999f) return "progress " + fixture.Step.LastProgress;
            return null;
        }

        private static string WalkGridAStarAndLos()
        {
            var grid = SyntheticGrid();
            var start = 1 * grid.Columns + 1;
            var goal = 1 * grid.Columns + 7;
            var path = GridPath.AStar(grid, start, goal);
            if (!path.Found) return "A* found no path";
            var straight = GridPath.AStar(grid, start, goal);
            if (straight.LengthMeters <= 6 * WalkGrid.CellSizeMeters)
                return "A* did not detour around the wall: " + straight.LengthMeters;
            if (GridPath.HasLineOfSight(grid, start, goal)) return "LOS crossed the wall";
            if (!GridPath.HasLineOfSight(grid, start, 1 * grid.Columns + 3)) return "LOS blocked on open cells";
            var field = GridPath.DistanceField(grid, start);
            if (field[goal] < 0f) return "distance field cannot reach the goal";

            // Open the wall: the direct route must now be clear and line of sight restored.
            for (var row = 0; row < grid.Rows; row++) grid.Flags[row * grid.Columns + 4] |= 1;
            if (!GridPath.HasLineOfSight(grid, start, goal)) return "LOS still blocked after opening the wall";
            return null;
        }

        private static WalkGrid SyntheticGrid()
        {
            var grid = new WalkGrid
            {
                MinX = 0f, MinZ = 0f, Columns = 8, Rows = 8, Heights = new float[64], Flags = new byte[64]
            };
            for (var i = 0; i < grid.Flags.Length; i++) grid.Flags[i] = 1;
            for (var row = 0; row < grid.Rows; row++)
                if (row != 6) grid.Flags[row * grid.Columns + 4] = 0;
            return grid;
        }

        private static string MetricsLineStable()
        {
            var sample = new TickSample(40, 1, 0.008333f, "site-1",
                new DayCounts
                {
                    Alive = 1, Sheltering = 2, Infected = 3, Collapsed = 4, Turned = 5, Dead = 6, Fled = 0,
                    FrontCells = 7, FrontRadiusM = 12.34f
                }, 0d);
            var line = TickMetrics.Line(sample);
            if (line != TickMetrics.Line(sample)) return "line changed between calls";
            foreach (var field in new[]
                     {
                         "\"tick\":40", "\"day\":1", "\"fraction\":0.008333", "\"city\":\"site-1\"",
                         "\"alive\":1", "\"sheltering\":2", "\"infected\":3", "\"collapsed\":4", "\"turned\":5",
                         "\"dead\":6", "\"fled\":0", "\"frontCells\":7", "\"frontRadiusM\":12.3",
                         "\"tickMs\":0.000"
                     })
                if (line.IndexOf(field, StringComparison.Ordinal) < 0) return "missing " + field;
            return null;
        }

        private static string PopulationConservedFixture()
        {
            var fixture = BuildProbeFixture();
            var counts = new int[PopulationStates.Count];
            var now = 0f;
            for (var tick = 0; tick < 7 * 120; tick++)
            {
                now += OutbreakStep.TickSeconds;
                fixture.Step.Step(1 + tick / 120, tick % 120 / (float)120, now);
                var total = fixture.Store.CollectStateCounts(counts);
                if (total != fixture.Store.PersonCount) return "tick " + tick + " total " + total;
            }

            return null;
        }

        private sealed class ProbeFixtureState
        {
            public GenerationResult Generation;
            public PopulationStore Store;
            public OutbreakStep Step;
        }

        private static ProbeFixtureState BuildProbeFixture()
        {
            var houses = new List<HouseRecord>();
            for (var i = 0; i < 40; i++)
            {
                houses.Add(new HouseRecord
                {
                    Id = "house-" + i,
                    SettlementId = "site-1",
                    Archetype = "Residential_House_12x12",
                    Kind = HouseKind.Residential,
                    X = 500f + (i % 8) * 20f,
                    Z = 500f + (i / 8) * 20f,
                    FootprintX = 12f,
                    FootprintZ = 12f,
                    Storeys = 2,
                    Registered = true
                });
            }

            var settlement = new SettlementRecord
            {
                Id = "site-1", Name = "ProbeCity", Named = true, RoadKey = -1,
                CenterX = 560f, CenterZ = 560f, HalfExtentX = 400f, HalfExtentZ = 400f
            };
            var field = DensityField.Build(settlement);
            var generation = PopulationGenerator.Generate(1, settlement, houses, field);
            return new ProbeFixtureState
            {
                Generation = generation,
                Store = generation.Store,
                Step = new OutbreakStep(generation.Store, field, 1234)
            };
        }
    }
}
