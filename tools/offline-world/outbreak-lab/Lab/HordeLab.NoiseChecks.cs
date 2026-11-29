// HordeLab.NoiseChecks.cs - the O3 gates that need a hand-built scenario rather than the sweep:
// zone lookup against a brute-force bounds scan, decay determinism with a fault-catching ledger,
// and a horde walking to the loudest zone without overshoot, teleport or leaving the field.
using System;
using Zombera.Tests.Population;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed partial class HordeLab
    {
        public static bool ZoneLookupCheck()
        {
            var zones = HordeZones.Build(PopulationTestFixture.Field(), 0);
            var field = zones.Field;
            var span = field.Columns * field.CellSizeMeters;
            var rng = new DeterministicRng(77);
            for (var i = 0; i < 20000; i++)
            {
                var x = rng.Range(field.MinX - span * 0.2f, field.MinX + span * 1.2f);
                var z = rng.Range(field.MinZ - span * 0.2f, field.MinZ + span * 1.2f);
                if (zones.ZoneAt(x, z) != BruteForceZone(zones, x, z)) return false;
            }

            foreach (var zone in zones.Zones)
            {
                if (zones.ZoneAt(zone.MinX, zone.MinZ) != zone.ZoneId) return false;
                if (zones.ZoneAt(zone.MaxX, zone.MaxZ) != BruteForceZone(zones, zone.MaxX, zone.MaxZ)) return false;
            }

            return zones.Zones.Count == 4;
        }

        private static int BruteForceZone(HordeZones zones, float x, float z)
        {
            foreach (var zone in zones.Zones)
            {
                if (x >= zone.MinX && x < zone.MaxX && z >= zone.MinZ && z < zone.MaxZ) return zone.ZoneId;
            }

            return -1;
        }

        /// <summary>Two aggregators fed the same events decay bit-identically, one half-life halves
        /// loudness exactly, the ledger closes, and an injected leak is caught.</summary>
        public static bool NoiseDecayCheck()
        {
            var a = FedNoise();
            var b = FedNoise();
            var before = a.Loudness[0];
            for (var i = 0; i < 10; i++)
            {
                a.Decay(OutbreakStep.TickSeconds);
                b.Decay(OutbreakStep.TickSeconds);
            }

            for (var zone = 0; zone < a.Loudness.Length; zone++)
            {
                if (BitConverter.DoubleToInt64Bits(a.Loudness[zone]) != BitConverter.DoubleToInt64Bits(b.Loudness[zone])) return false;
            }

            var halved = FedNoise();
            halved.Decay(HordeNoise.HalfLifeSeconds);
            var closes = a.LedgerError() < 1e-9 && Math.Abs(halved.Loudness[0] - before * 0.5) < 1e-12;
            a.Loudness[1] += 0.25;
            return before > 0 && closes && a.LedgerError() > 0.2;
        }

        private static HordeNoise FedNoise()
        {
            var noise = new HordeNoise(HordeZones.Build(PopulationTestFixture.Field(), 0));
            var rng = new DeterministicRng(5);
            var field = noise.Zones.Field;
            for (var i = 0; i < 500; i++) noise.Submit(rng.Range(0, 10), field.MinX + rng.Range(-50f, 550f), field.MinZ + rng.Range(-50f, 550f));
            noise.Submit(1, field.MinX + 1f, field.MinZ + 1f);
            return noise;
        }

        /// <summary>A horde under steady gunfire in the farthest zone closes on it every tick and arrives.</summary>
        public static bool MigrationCheck()
        {
            // One horde, no forming: merging would otherwise swap the horde being followed.
            var lab = Isolated(3);
            lab.ScenarioNoise = false;
            lab.Noise.Decay(3600f);
            var horde = lab.Hordes[0];
            var target = FarthestZone(lab.Zones, horde);
            lab.Zones.CentreOf(target, out var shotX, out var shotZ);
            var distance = float.MaxValue;
            for (var tick = 0; tick < 120; tick++)
            {
                lab.Noise.Submit(1, shotX, shotZ);
                lab.Noise.Submit(1, shotX, shotZ);
                lab.Noise.TargetOf(target, out var targetX, out var targetZ);
                lab.Tick();
                if (!lab.Hordes.Contains(horde)) return false;
                var now = MathF.Sqrt((horde.centreX - targetX) * (horde.centreX - targetX) + (horde.centreZ - targetZ) * (horde.centreZ - targetZ));
                if (now > distance + 0.01f) return false;
                distance = now;
            }

            lab.Audit();
            return lab.Zones.ZoneAt(horde.centreX, horde.centreZ) == target && lab.MaxStep <= 8f && lab.Violations == 0;
        }

        private static int FarthestZone(HordeZones zones, LabHorde horde)
        {
            var best = 0;
            var bestDistance = -1f;
            foreach (var zone in zones.Zones)
            {
                zones.CentreOf(zone.ZoneId, out var x, out var z);
                var distance = (x - horde.centreX) * (x - horde.centreX) + (z - horde.centreZ) * (z - horde.centreZ);
                if (distance <= bestDistance) continue;
                best = zone.ZoneId;
                bestDistance = distance;
            }

            return best;
        }
    }
}
