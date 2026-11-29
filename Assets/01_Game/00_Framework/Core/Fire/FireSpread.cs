// Scope: F0 fire core - deterministic structure-to-structure spread, one bounded roll per spread step.
using System;

namespace Zombera.Fire
{
    /// <summary>One structure the spread reads. Id must stay the same across save and reload.</summary>
    public struct FireSpreadNode
    {
        public int Id;
        public float X;
        public float Z;
        public float Flammability01;
        public float Wetness01;

        /// <summary>True only for <see cref="FirePhase.Burning"/>; igniting and dying fires do not spread.</summary>
        public bool Burning;
    }

    /// <summary>Spread state saved with the fire records: the world seed and the last rolled step.</summary>
    public struct FireSpreadState
    {
        public int Seed;
        public long LastStep;
    }

    public static class FireSpread
    {
        public static long StepIndex(FireSpreadTuning t, double nowGameHour)
        {
            return (long)Math.Floor(nowGameHour / t.StepGameHours);
        }

        /// <summary>
        /// Rolls the current spread step once and writes the ignited node indices into
        /// <paramref name="ignited"/>. Steps skipped while unloaded are not replayed, like rain.
        /// The roll is a hash of seed, step and node ids, so it needs no random state.
        /// </summary>
        public static int Step(ref FireSpreadState state, FireSpreadTuning t, double nowGameHour,
            FireSpreadNode[] nodes, int nodeCount, int[] ignited)
        {
            if (t == null) throw new ArgumentNullException(nameof(t));
            if (nodes == null) throw new ArgumentNullException(nameof(nodes));
            if (ignited == null) throw new ArgumentNullException(nameof(ignited));

            var step = StepIndex(t, nowGameHour);
            if (step <= state.LastStep) return 0;
            state.LastStep = step;

            var count = 0;
            var cap = Math.Min(t.MaxIgnitionsPerStep, ignited.Length);
            nodeCount = Math.Min(nodeCount, nodes.Length);
            for (var source = 0; source < nodeCount && count < cap; source++)
            {
                if (!nodes[source].Burning) continue;
                count = RollNeighbours(state.Seed, step, t, nodes, nodeCount, source, ignited, count, cap);
            }

            return count;
        }

        /// <summary>Ignition chance for one roll; zero for non-flammable or fully damped neighbours.</summary>
        public static float Chance(FireSpreadTuning t, in FireSpreadNode target)
        {
            var dryShare = 1f - Clamp01(target.Wetness01) * Clamp01(t.WetnessDamping);
            return Clamp01(t.BaseChance * Clamp01(target.Flammability01) * dryShare);
        }

        private static int RollNeighbours(int seed, long step, FireSpreadTuning t, FireSpreadNode[] nodes,
            int nodeCount, int source, int[] ignited, int count, int cap)
        {
            for (var target = 0; target < nodeCount && count < cap; target++)
            {
                if (!Catches(seed, step, t, nodes[source], nodes[target])) continue;
                if (Array.IndexOf(ignited, target, 0, count) >= 0) continue;
                ignited[count++] = target;
            }

            return count;
        }

        private static bool Catches(int seed, long step, FireSpreadTuning t, in FireSpreadNode source,
            in FireSpreadNode target)
        {
            if (target.Burning || target.Flammability01 <= 0f) return false;
            var dx = target.X - source.X;
            var dz = target.Z - source.Z;
            if (dx * dx + dz * dz > t.Radius * t.Radius) return false;
            return Roll01(seed, step, source.Id, target.Id) < Chance(t, target);
        }

        // SplitMix64 rounds; System.HashCode is seeded per process, so it would break save/reload parity.
        private static float Roll01(int seed, long step, int sourceId, int targetId)
        {
            var h = Mix((ulong)(uint)seed + 0x9E3779B97F4A7C15UL);
            h = Mix(h ^ (ulong)step);
            h = Mix(h ^ (uint)sourceId);
            h = Mix(h ^ ((ulong)(uint)targetId << 32));
            return (h >> 40) * (1f / (1 << 24));
        }

        private static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            return value > 1f ? 1f : value;
        }
    }
}
