// HordeLab.RuleChecks.cs - gates for the O3 horde rules (docs/zombie-hordes-design.md sections 3-4):
// the 35/65 dense/sparse split and sparseShare, cell-graph drift, attraction hold by noise radius,
// return home after 2 quiet minutes, and merging within 25 m. Each check takes a fault, and
// RulesCatchFaults proves every check fails when its rule is broken.
using System;
using Zombera.Tests.Population;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed partial class HordeLab
    {
        private const int GunshotType = 1, ExplosionType = 2;

        /// <summary>Dense cells cover 35 % of the field (+-10 points), are the densest cells, and every
        /// zone's SparseShare matches a recount of its cells.</summary>
        public static bool SplitCheck(Action<HordeZones> fault = null)
        {
            var zones = HordeZones.Build(PopulationTestFixture.Field(), 0);
            fault?.Invoke(zones);
            var cells = new int[zones.Zones.Count];
            var sparse = new int[zones.Zones.Count];
            var dense = 0;
            var minDense = float.MaxValue;
            var maxSparse = float.MinValue;
            for (var cell = 0; cell < zones.DenseCell.Length; cell++)
            {
                var density = zones.Field.CellDensity(cell);
                cells[zones.ZoneOfCell(cell)]++;
                if (zones.DenseCell[cell]) { dense++; minDense = Math.Min(minDense, density); }
                else { sparse[zones.ZoneOfCell(cell)]++; maxSparse = Math.Max(maxSparse, density); }
            }

            var share = dense / (float)zones.DenseCell.Length;
            if (Math.Abs(share - HordeZones.DenseAreaShare) > 0.10f || minDense < maxSparse) return false;
            foreach (var zone in zones.Zones)
            {
                if (Math.Abs(zone.SparseShare - sparse[zone.ZoneId] / (float)cells[zone.ZoneId]) > 1e-6f) return false;
            }
            return true;
        }

        /// <summary>A quiet horde wanders cell centre to cell centre without a waypoint off the graph.</summary>
        public static bool GraphCheck(Action<HordeLab> fault = null)
        {
            var lab = Isolated(4);
            lab.ScenarioNoise = false;
            lab.Noise.Decay(3600f);
            var moves = lab.WaypointMoves;
            var violations = lab.GraphViolations;
            fault?.Invoke(lab);
            for (var tick = 0; tick < 60; tick++) lab.Tick();
            return lab.GraphViolations == violations && lab.WaypointMoves > moves;
        }

        /// <summary>One explosion (radius 220 m, capped at 60 s) and one gunshot (120 m, 50 s) each hold the
        /// horde that long after the zone goes quiet, plus 30 s on the target, to within one tick.</summary>
        public static bool HoldCheck(Action<HordeLab> fault = null)
        {
            var lab = Isolated(5);
            lab.ScenarioNoise = false;
            fault?.Invoke(lab);
            return HoldMatches(lab, ExplosionType) && HoldMatches(lab, GunshotType);
        }

        private static bool HoldMatches(HordeLab lab, int noiseType)
        {
            lab.Noise.Decay(3600f);
            var horde = lab.Hordes[0];
            lab.Zones.CentreOf(0, out var x, out var z);
            lab.Noise.Submit(noiseType, x, z);
            var lastLoud = -1f;
            for (var tick = 0; tick < 60; tick++)
            {
                lab.Tick();
                if (lab.Noise.LoudestZone() >= 0) lastLoud = lab._clock;
                else if (horde.state != HordeState.Attracted) return lastLoud > 0f && HeldFor(lab._clock - lastLoud, noiseType);
            }
            return false;
        }

        private static bool HeldFor(float seconds, int noiseType) =>
            Math.Abs(seconds - (HordeNoise.AttractSeconds(noiseType) + 30f)) < OutbreakStep.TickSeconds;

        /// <summary>Pulled into the zone farthest from home by gunfire, the horde starts home only after
        /// 2 minutes without noise (to within one tick) and gets back into its home zone.</summary>
        public static bool ReturnCheck(Action<HordeLab> fault = null)
        {
            var lab = Isolated(6);
            lab.ScenarioNoise = false;
            lab.Noise.Decay(3600f);
            fault?.Invoke(lab);
            var horde = lab.Hordes[0];
            var away = AwayZone(lab.Zones, horde.homeZone);
            lab.Zones.CentreOf(away, out var x, out var z);
            for (var tick = 0; tick < 300; tick++)
            {
                lab.Noise.Submit(GunshotType, x, z);
                lab.Tick();
                if (lab.ZoneOfHorde(horde) == away) break;
            }
            return lab.ZoneOfHorde(horde) == away && ReturnsHome(lab, horde);
        }

        private static bool ReturnsHome(HordeLab lab, LabHorde horde)
        {
            var quietFor = -1f;
            for (var tick = 0; tick < 400; tick++)
            {
                lab.Tick();
                if (quietFor < 0f && horde.state == HordeState.Returning) quietFor = lab._clock - horde.lastNoise;
                if (quietFor >= 0f && lab.ZoneOfHorde(horde) == horde.homeZone)
                    return Math.Abs(quietFor - 120f) < OutbreakStep.TickSeconds;
            }
            return false;
        }

        private static int AwayZone(HordeZones zones, int homeZone)
        {
            zones.CentreOf(homeZone, out var homeX, out var homeZ);
            var best = homeZone;
            var bestDistance = -1f;
            foreach (var zone in zones.Zones)
            {
                zones.CentreOf(zone.ZoneId, out var x, out var z);
                var distance = (x - homeX) * (x - homeX) + (z - homeZ) * (z - homeZ);
                if (distance <= bestDistance) continue;
                best = zone.ZoneId;
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>Two hordes 30 m apart stay two; 20 m apart the larger absorbs the smaller with the
        /// total, flags and audit unchanged.</summary>
        public static bool MergeCheck(Action<HordeLab> fault = null)
        {
            var lab = Isolated(7);
            fault?.Invoke(lab);
            var big = lab.Hordes[0];
            var total = big.count;
            var flagged = lab._store.CountFlag((int)PersonFlags.HordeMember);
            var small = SplitOff(lab, big, total / 3, 30f);
            lab.MergeClose();
            var keptApart = lab.Hordes.Count == 2;
            small.centreX = big.centreX + 20f;
            lab.MergeClose();
            var violations = lab.Violations;
            lab.Audit();
            return keptApart && lab.Hordes.Count == 1 && lab.Hordes[0] == big && big.count == total
                && lab._store.CountFlag((int)PersonFlags.HordeMember) == flagged && lab.Violations == violations;
        }

        private static LabHorde SplitOff(HordeLab lab, LabHorde from, int count, float gap)
        {
            var part = new LabHorde
            {
                ids = new int[Math.Max(count, MaxStrength)],
                count = count, homeZone = from.homeZone, wayCell = from.wayCell,
                centreX = from.centreX + gap, centreZ = from.centreZ,
            };
            from.count -= count;
            Array.Copy(from.ids, from.count, part.ids, 0, count);
            lab.Hordes.Add(part);
            return part;
        }

        /// <summary>Negative controls: each check above must fail when its rule is broken.</summary>
        public static bool RulesCatchFaults() =>
            !SplitCheck(zones => Array.Fill(zones.DenseCell, true))
            && !SplitCheck(zones => zones.Zones[0].SparseShare += 0.1f)
            && !GraphCheck(lab => lab.Hordes[0].wayCell = FarCell(lab, lab.Hordes[0]))
            && !HoldCheck(lab => lab.KeepSeconds = 0f)
            && !ReturnCheck(lab => lab.ReturnAfterSeconds = 0f)
            && !MergeCheck(lab => lab.MergeMeters = 40f);

        private static int FarCell(HordeLab lab, LabHorde horde) =>
            lab.CellOf(horde) < lab._field.CellCount / 2 ? lab._field.CellCount - 1 : 0;

        /// <summary>A primed lab reduced to its first horde, with forming off, so a check follows one horde.</summary>
        private static HordeLab Isolated(int seed)
        {
            var lab = Primed(seed);
            lab.Forming = false;
            for (var i = lab.Hordes.Count - 1; i > 0; i--)
            {
                lab._store.ReleaseZombies(lab.Hordes[i].ids, lab.Hordes[i].count);
                lab.Hordes.RemoveAt(i);
            }
            return lab;
        }
    }
}
