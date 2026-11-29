// HordeNoise.cs - multi-event noise aggregator for the horde layer (docs/zombie-hordes-design.md
// section 4 "Noise attraction"). Events sum into the zone that holds them and decay with a fixed
// half-life, so sustained gunfire outweighs one shot. A ledger proves no weight is lost or doubled:
// Submitted == sum(Loudness) + Decayed + Unzoned. Unity-free and allocation-free after construction.
using System;

namespace Zombera.World.Population
{
    public sealed class HordeNoise
    {
        // Indexed by Zombera.Core.NoiseType (GameEvents.cs, Unity-side): Generic, Gunshot, Explosion,
        // Voice, Work, Engine, Horn, Crash, Trap, Fire. Weight 0 = ignored by hordes.
        private static readonly float[] TypeWeight = { 0f, 0.7f, 1f, 0f, 0f, 0.2f, 0.4f, 0.5f, 0f, 0f };

        // Hearing radius in metres per NoiseType, from the design table; 0 = never attracts.
        private static readonly float[] TypeRadius = { 0f, 120f, 220f, 0f, 0f, 40f, 70f, 90f, 0f, 0f };

        public const float HalfLifeSeconds = 30f;
        /// <summary>Zone loudness a horde follows; above one horn, below two decayed gunshots.</summary>
        public const double AttractThreshold = 0.5;

        public readonly HordeZones Zones;
        public readonly double[] Loudness;
        /// <summary>Longest attraction time among the events behind a zone's current loud spell.</summary>
        public readonly float[] HoldSeconds;
        public double Submitted, Decayed, Unzoned;
        private readonly double[] _sumX, _sumZ;

        public HordeNoise(HordeZones zones)
        {
            Zones = zones;
            Loudness = new double[zones.Zones.Count];
            HoldSeconds = new float[Loudness.Length];
            _sumX = new double[Loudness.Length];
            _sumZ = new double[Loudness.Length];
        }

        public static float WeightOf(int noiseType) =>
            noiseType >= 0 && noiseType < TypeWeight.Length ? TypeWeight[noiseType] : 0f;

        /// <summary>Attracted time for one event: clamp(20 + radius / 4, 20, 60) seconds.</summary>
        public static float AttractSeconds(int noiseType)
        {
            var radius = noiseType >= 0 && noiseType < TypeRadius.Length ? TypeRadius[noiseType] : 0f;
            return Math.Min(60f, Math.Max(20f, 20f + radius / 4f));
        }

        /// <summary>Adds one event; returns false when hordes ignore its type.</summary>
        public bool Submit(int noiseType, float x, float z)
        {
            double weight = WeightOf(noiseType);
            if (weight <= 0.0) return false;
            Submitted += weight;
            var zone = Zones.ZoneAt(x, z);
            if (zone < 0)
            {
                Unzoned += weight;
                return true;
            }

            Loudness[zone] += weight;
            HoldSeconds[zone] = Math.Max(HoldSeconds[zone], AttractSeconds(noiseType));
            _sumX[zone] += weight * x;
            _sumZ[zone] += weight * z;
            return true;
        }

        public void Decay(float seconds)
        {
            var keep = Math.Pow(0.5, seconds / HalfLifeSeconds);
            for (var zone = 0; zone < Loudness.Length; zone++)
            {
                Decayed += Loudness[zone] * (1.0 - keep);
                Loudness[zone] *= keep;
                _sumX[zone] *= keep;
                _sumZ[zone] *= keep;
                // A quiet zone starts its next loud spell with a fresh hold.
                if (Loudness[zone] < AttractThreshold) HoldSeconds[zone] = 0f;
            }
        }

        /// <summary>Loudest zone at or above the attraction threshold; ties go to the lower id. -1 when quiet.</summary>
        public int LoudestZone()
        {
            var best = -1;
            var bestLoudness = AttractThreshold;
            for (var zone = 0; zone < Loudness.Length; zone++)
            {
                if (Loudness[zone] < bestLoudness) continue;
                if (best >= 0 && Loudness[zone] == bestLoudness) continue;
                best = zone;
                bestLoudness = Loudness[zone];
            }

            return best;
        }

        /// <summary>Weighted noise centre of a zone, snapped to the nearest cell centre.</summary>
        public void TargetOf(int zone, out float x, out float z)
        {
            var field = Zones.Field;
            var cell = field.CellIndexAt((float)(_sumX[zone] / Loudness[zone]), (float)(_sumZ[zone] / Loudness[zone]));
            x = field.CellCenterX(cell);
            z = field.CellCenterZ(cell);
        }

        public double LedgerError()
        {
            var held = 0.0;
            for (var zone = 0; zone < Loudness.Length; zone++) held += Loudness[zone];
            return Math.Abs(Submitted - (held + Decayed + Unzoned));
        }
    }
}
