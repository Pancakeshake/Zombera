// Distance, link and hop rules: XZ only, double maths, squared comparison, inclusive at the range.
namespace Zombera.Power
{
    using System;
    using System.Collections.Generic;

    internal static class PowerLinkRules
    {
        public static bool Within(PowerNode left, PowerNode right, double range)
        {
            if (!left.HasPosition || !right.HasPosition)
            {
                return false;
            }

            if (!(range > 0.0))
            {
                return false;
            }

            return DistanceSquared(left, right) <= range * range;
        }

        public static double DistanceSquared(PowerNode left, PowerNode right)
        {
            double dx = left.X - right.X;
            double dz = left.Z - right.Z;
            return (dx * dx) + (dz * dz);
        }

        public static bool IsLive(int hop, PowerTuning tuning)
        {
            return hop >= 0 && hop <= tuning.MaxPoleHops;
        }

        public static int[] ComputePoleHops(List<PowerNode> sources, List<PowerNode> poles, PowerTuning tuning)
        {
            var hops = new int[poles.Count];
            for (int i = 0; i < hops.Length; i++)
            {
                hops[i] = -1;
            }

            var queue = new Queue<int>();
            for (int p = 0; p < poles.Count; p++)
            {
                if (!LinksToAnySource(sources, poles[p], tuning))
                {
                    continue;
                }

                hops[p] = 1;
                queue.Enqueue(p);
            }

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                int nextHop = hops[current] + 1;
                for (int q = 0; q < poles.Count; q++)
                {
                    if (hops[q] >= 0)
                    {
                        continue;
                    }

                    if (!Within(poles[current], poles[q], tuning.PoleRangeMeters))
                    {
                        continue;
                    }

                    hops[q] = nextHop;
                    queue.Enqueue(q);
                }
            }

            return hops;
        }

        public static void UnionGraph(
            List<PowerNode> sources,
            List<PowerNode> poles,
            int[] hops,
            PowerTuning tuning,
            PowerUnionFind union)
        {
            UnionSources(sources, union);
            UnionSourcePoles(sources, poles, hops, tuning, union);
            UnionPoles(sources.Count, poles, hops, tuning, union);
        }

        private static bool LinksToAnySource(List<PowerNode> sources, PowerNode pole, PowerTuning tuning)
        {
            for (int i = 0; i < sources.Count; i++)
            {
                double range = Math.Max(sources[i].RangeMeters, tuning.PoleRangeMeters);
                if (Within(sources[i], pole, range))
                {
                    return true;
                }
            }

            return false;
        }

        private static void UnionSources(List<PowerNode> sources, PowerUnionFind union)
        {
            for (int i = 0; i < sources.Count; i++)
            {
                for (int j = i + 1; j < sources.Count; j++)
                {
                    double range = Math.Max(sources[i].RangeMeters, sources[j].RangeMeters);
                    if (Within(sources[i], sources[j], range))
                    {
                        union.Union(i, j);
                    }
                }
            }
        }

        private static void UnionSourcePoles(
            List<PowerNode> sources,
            List<PowerNode> poles,
            int[] hops,
            PowerTuning tuning,
            PowerUnionFind union)
        {
            for (int p = 0; p < poles.Count; p++)
            {
                if (!IsLive(hops[p], tuning))
                {
                    continue;
                }

                for (int s = 0; s < sources.Count; s++)
                {
                    double range = Math.Max(sources[s].RangeMeters, tuning.PoleRangeMeters);
                    if (Within(sources[s], poles[p], range))
                    {
                        union.Union(s, sources.Count + p);
                    }
                }
            }
        }

        private static void UnionPoles(
            int sourceCount,
            List<PowerNode> poles,
            int[] hops,
            PowerTuning tuning,
            PowerUnionFind union)
        {
            for (int i = 0; i < poles.Count; i++)
            {
                if (!IsLive(hops[i], tuning))
                {
                    continue;
                }

                for (int j = i + 1; j < poles.Count; j++)
                {
                    if (!IsLive(hops[j], tuning))
                    {
                        continue;
                    }

                    if (Within(poles[i], poles[j], tuning.PoleRangeMeters))
                    {
                        union.Union(sourceCount + i, sourceCount + j);
                    }
                }
            }
        }
    }
}
