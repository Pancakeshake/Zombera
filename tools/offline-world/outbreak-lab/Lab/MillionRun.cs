// Runs one seeded island through the outbreak model, observing the same ticks at four body caps.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal static partial class MillionRun
    {
        private const int Seed = 1;
        private const int TargetPeople = 1_000_000;
        private const int BudgetSeconds = 120;
        private const long BudgetManagedBytes = 1_610_612_736;
        private const float RadiusMeters = 120f;

        public static int Run(string outDir)
        {
            var clock = Stopwatch.StartNew();
            var generation = GenerateIsland();
            var peakManaged = SampleManagedBytes();
            var store = generation.Store;
            var seeded = store.PersonCount;
            var step = new OutbreakStep(store, store.Field, Seed);
            var bodies = new Materialization(store, store.Field, RadiusMeters);
            var previousCap = ZombieCap.HardCap;
            try
            {
                Simulate(step, bodies, ref peakManaged);
            }
            finally
            {
                ZombieCap.Configure(previousCap);
            }

            clock.Stop();
            using var process = Process.GetCurrentProcess();
            var wallSeconds = clock.Elapsed.TotalSeconds;
            var peakWorkingSet = process.PeakWorkingSet64;
            var gates = CheckGates(seeded, generation.IdOverflow, wallSeconds, peakManaged, bodies.Tiers);
            var report = new
            {
                seed = Seed, seeded, days = Program.Days, ticksPerDay = OutbreakSweep.TicksPerDay,
                wallSeconds, budgetSeconds = BudgetSeconds, peakManagedBytes = peakManaged,
                budgetManagedBytes = BudgetManagedBytes, peakWorkingSetBytes = peakWorkingSet,
                radiusMeters = RadiusMeters, maxEligible = bodies.MaxEligible,
                perTier = bodies.Tiers,
                perDay = bodies.Tiers.SelectMany(t => t.Days).OrderBy(row => row.day).ThenBy(row => row.cap),
                gates, pass = gates["pass"]
            };
            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { IncludeFields = true, WriteIndented = true });
            File.WriteAllText(Path.Combine(outDir, "report.json"), json);
            PrintSummary(report.pass, seeded, wallSeconds, peakManaged, peakWorkingSet, bodies);
            return report.pass ? 0 : 1;
        }

        private static GenerationResult GenerateIsland()
        {
            // Each of the 93 x 93 apartment lots has 40 two-bedroom flats (about 118 residents).
            const int lotsPerSide = 93;
            const float lotMeters = 60f;
            const float halfExtent = lotsPerSide * lotMeters * 0.5f;
            var island = new SettlementRecord
            {
                Id = "million-island", Name = "Island", Named = true, RoadKey = 1,
                HalfExtentX = halfExtent, HalfExtentZ = halfExtent
            };
            var houses = new List<HouseRecord>(lotsPerSide * lotsPerSide);
            for (var i = 0; i < lotsPerSide * lotsPerSide; i++)
            {
                var x = (i % lotsPerSide + 0.5f) * lotMeters - halfExtent;
                var z = (i / lotsPerSide + 0.5f) * lotMeters - halfExtent;
                houses.Add(new HouseRecord
                {
                    Id = "block-" + i, SettlementId = island.Id, Archetype = "Apartment_Island",
                    Kind = HouseKind.Apartment, X = x, Z = z, DoorX = x, DoorZ = z + 11f,
                    FootprintX = 28f, FootprintZ = 22f, Storeys = 5, Registered = true,
                    ApartmentUnits = 40, ApartmentBedroomsPerUnit = 2
                });
            }
            return PopulationGenerator.Generate(Seed, island, houses, DensityField.Build(island), cityOrdinal: 0);
        }

        private static void Simulate(OutbreakStep step, Materialization bodies, ref long peakManaged)
        {
            var counts = new int[PopulationStates.Count];
            var now = 0f;
            for (var day = 1; day <= Program.Days; day++)
            {
                for (var tick = 0; tick < OutbreakSweep.TicksPerDay; tick++)
                {
                    now += OutbreakStep.TickSeconds;
                    step.Step(day, tick / (float)OutbreakSweep.TicksPerDay, now);
                    bodies.Tick();
                }
                step.Store.CollectStateCounts(counts);
                bodies.EndDay(day, counts);
                peakManaged = Math.Max(peakManaged, SampleManagedBytes());
            }
        }

        private static long SampleManagedBytes() =>
            Math.Max(GC.GetTotalMemory(false), GC.GetGCMemoryInfo().HeapSizeBytes);

        private static Dictionary<string, bool> CheckGates(int seeded, bool overflow, double seconds,
            long peakManaged, Tier[] tiers)
        {
            var gates = new Dictionary<string, bool>
            {
                ["million_seeded"] = !overflow && seeded >= TargetPeople && seeded < PopulationIds.LocalIndexLimit,
                ["million_under_120s"] = seconds < BudgetSeconds,
                ["million_under_1_5gib"] = peakManaged < BudgetManagedBytes,
                ["tier_cap_held_all_tiers"] = tiers.All(t => t.capViolations == 0),
                ["one_body_per_person_all_tiers"] = tiers.All(t => t.oneBodyViolations == 0),
                ["people_conserved_all_tiers"] = tiers.All(t => t.conservationViolations == 0),
                ["materialization_exercised"] = tiers.All(t => t.maxLive == t.cap)
            };
            gates["pass"] = gates.Values.All(held => held);
            return gates;
        }

        private static void PrintSummary(bool pass, int seeded, double seconds, long managed, long workingSet,
            Materialization bodies)
        {
            Console.WriteLine($"million-run {(pass ? "PASS" : "FAIL")}");
            Console.WriteLine($"seed={Seed} seeded={seeded} days={Program.Days} ticksPerDay={OutbreakSweep.TicksPerDay}");
            Console.WriteLine($"wallSeconds={seconds:F2} budgetSeconds={BudgetSeconds}");
            Console.WriteLine($"peakManagedMiB={managed / 1048576d:F2} budgetManagedMiB={BudgetManagedBytes / 1048576}");
            Console.WriteLine($"peakWorkingSetMiB={workingSet / 1048576d:F2}");
            foreach (var t in bodies.Tiers)
                Console.WriteLine($"cap={t.cap} maxLive={t.maxLive} grants={t.totalGrants} refusalsAtCap={t.refusalsAtCap} " +
                    $"violations(cap/duplicate/conservation)={t.capViolations}/{t.oneBodyViolations}/{t.conservationViolations}");
            Console.WriteLine($"radiusMeters={RadiusMeters} peakEligibleTurned={bodies.MaxEligible}");
        }
    }
}
