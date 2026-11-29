// OutbreakSweep.cs - one seeded 30-day run of the real OutbreakStep over a PopulationStore city,
// with per-day KPIs and the O1 invariants (person-ID conservation, no NaN) audited every day.
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Zombera.Tests.Population;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed class DayKpi
    {
        public int day, total, alive, infected, collapsed, turned, dead, fled, sheltering, overrunHouseholds;
        public long seeded, householdInfections, cellInfections;
        public float progress;
        public int hordes, claimed;
        public long cellCrossings;
        public int loudestZone;
        public double noiseSubmitted;
    }

    internal sealed class CellGrid
    {
        public int[] persons, alive, infectedFamily, dead;
    }

    internal sealed class SeedRun
    {
        public int seed, persons, households, columns, rows;
        public int conservationDiff, idViolations, nanCount;
        public int hordesFormed, hordeViolations;
        public string firstHordeViolation;
        public double noiseLedgerError;
        public float maxHordeStep;
        public int attractedSteps;
        public int merges, waypointMoves, graphViolations;
        public float denseTurnedShare;
        public int sieges, siegeHours, siegeKills;
        public float survivorShare;
        [JsonIgnore] public int[] hordeVisits;
        [JsonIgnore] public bool[] denseCells;
        public List<DayKpi> days = new();
        [JsonIgnore] public Dictionary<int, CellGrid> grids = new();
    }

    internal static class OutbreakSweep
    {
        internal const int TicksPerDay = 120;

        public static SeedRun Run(int seed, int days, int[] gridDays, Action<OutbreakStep> configure = null)
        {
            var field = PopulationTestFixture.Field();
            var store = NewCity(seed, field);
            var step = new OutbreakStep(store, field, seed);
            configure?.Invoke(step);
            var hordes = new HordeLab(step, seed);
            var run = new SeedRun
            {
                seed = seed, persons = store.PersonCount, households = store.HouseholdCount,
                columns = field.Columns, rows = field.Rows,
            };
            var ids = Ids(store);
            run.idViolations = ids.Length - new HashSet<int>(ids).Count;
            var counts = new int[PopulationStates.Count];
            var now = 0f;
            for (var day = 1; day <= days; day++)
            {
                now = RunDay(step, day, now);
                var kpi = Collect(step, store, day, counts);
                hordes.Audit();
                kpi.hordes = hordes.Hordes.Count;
                kpi.claimed = hordes.ClaimedTotal;
                kpi.cellCrossings = hordes.Crossings;
                kpi.loudestZone = hordes.Noise.LoudestZone();
                kpi.noiseSubmitted = hordes.Noise.Submitted;
                run.days.Add(kpi);
                Audit(run, store, step, ids, kpi.total);
                if (Array.IndexOf(gridDays, day) >= 0) run.grids[day] = Grid(store, field);
            }
            run.hordesFormed = hordes.Formed;
            run.hordeViolations = hordes.Violations;
            run.firstHordeViolation = hordes.FirstViolation;
            run.noiseLedgerError = hordes.MaxLedgerError;
            run.maxHordeStep = hordes.MaxStep;
            run.attractedSteps = hordes.AttractedSteps;
            run.merges = hordes.Merges;
            run.waypointMoves = hordes.WaypointMoves;
            run.graphViolations = hordes.GraphViolations;
            run.denseTurnedShare = hordes.DenseTurnedShare();
            run.hordeVisits = hordes.Visits;
            run.denseCells = hordes.Zones.DenseCell;
            run.sieges = hordes.Siege.Sieges;
            run.siegeHours = hordes.Siege.HoursResolved;
            run.siegeKills = hordes.SiegeKills;
            var last = run.days[run.days.Count - 1];
            run.survivorShare = (last.alive + last.sheltering) / (float)Math.Max(1, last.total);
            return run;
        }

        /// <summary>Negative control: the audit must flag a renumbered person, a NaN position and a
        /// lost record, or its zeros in the real runs prove nothing.</summary>
        public static bool AuditSelfCheck()
        {
            var field = PopulationTestFixture.Field();
            var store = NewCity(1, field);
            var step = new OutbreakStep(store, field, 1);
            var ids = Ids(store);
            var run = new SeedRun();
            store.PersonId[0]++;
            store.X[1] = float.NaN;
            Audit(run, store, step, ids, store.PersonCount - 1);
            return run.idViolations == 1 && run.nanCount == 1 && run.conservationDiff == 1;
        }

        internal static PopulationStore NewCity(int seed, DensityField field) =>
            PopulationGenerator.Generate(seed, PopulationTestFixture.Settlement(), PopulationTestFixture.Houses(), field).Store;

        private static int[] Ids(PopulationStore store)
        {
            var ids = new int[store.PersonCount];
            Array.Copy(store.PersonId, ids, ids.Length);
            return ids;
        }

        // The horde stage runs inside Step through OutbreakStep.HordeStage (after Barricades, before Flush).
        internal static float RunDay(OutbreakStep step, int day, float now)
        {
            for (var tick = 0; tick < TicksPerDay; tick++)
            {
                now += OutbreakStep.TickSeconds;
                step.Step(day, tick / (float)TicksPerDay, now);
            }
            return now;
        }

        private static DayKpi Collect(OutbreakStep step, PopulationStore store, int day, int[] counts)
        {
            var total = store.CollectStateCounts(counts);
            return new DayKpi
            {
                day = day, total = total,
                alive = counts[(int)PersonState.Alive], infected = counts[(int)PersonState.Infected],
                collapsed = counts[(int)PersonState.Collapsed], turned = counts[(int)PersonState.Turned],
                dead = counts[(int)PersonState.Dead], fled = counts[(int)PersonState.Fled],
                sheltering = counts[(int)PersonState.Sheltering],
                overrunHouseholds = step.OverrunHouseholds, seeded = step.SeededTotal,
                householdInfections = step.HouseholdInfections, cellInfections = step.CellInfections,
                progress = step.LastProgress,
            };
        }

        private static void Audit(SeedRun run, PopulationStore store, OutbreakStep step, int[] ids, int total)
        {
            var diff = Math.Abs(total - ids.Length) + Math.Abs(store.PersonCount - ids.Length);
            run.conservationDiff = Math.Max(run.conservationDiff, diff);
            var count = Math.Min(store.PersonCount, ids.Length);
            for (var i = 0; i < count; i++)
            {
                if (store.PersonId[i] != ids[i]) run.idViolations++;
                if (!float.IsFinite(store.X[i]) || !float.IsFinite(store.Z[i]) || float.IsNaN(store.RiseAt[i])) run.nanCount++;
            }
            if (float.IsNaN(step.LastProgress)) run.nanCount++;
        }

        private static CellGrid Grid(PopulationStore store, DensityField field)
        {
            var cells = field.CellCount;
            var grid = new CellGrid { persons = new int[cells], alive = new int[cells], infectedFamily = new int[cells], dead = new int[cells] };
            for (var i = 0; i < store.PersonCount; i++)
            {
                var cell = store.CellId[i];
                if (cell < 0 || cell >= cells) continue;
                var state = store.State[i];
                grid.persons[cell]++;
                if (PopulationStates.IsExposed(state)) grid.alive[cell]++;
                else if (PopulationStates.IsInfectedFamily(state)) grid.infectedFamily[cell]++;
                else if (state == (int)PersonState.Dead) grid.dead[cell]++;
            }
            return grid;
        }
    }
}
