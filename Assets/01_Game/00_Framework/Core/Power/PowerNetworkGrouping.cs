// Groups sources and live poles into connected components keyed by their ordinal smallest source id.
namespace Zombera.Power
{
    using System.Collections.Generic;

    internal static class PowerNetworkGrouping
    {
        public static List<PowerNetworkDraft> Group(
            List<PowerNode> sources,
            List<PowerNode> poles,
            int[] hops,
            PowerTuning tuning)
        {
            var union = new PowerUnionFind(sources.Count + poles.Count);
            PowerLinkRules.UnionGraph(sources, poles, hops, tuning, union);

            var byRoot = new Dictionary<int, PowerNetworkDraft>();
            AddSources(sources, union, byRoot);
            AddPoles(sources.Count, poles, hops, tuning, union, byRoot);

            var drafts = new List<PowerNetworkDraft>(byRoot.Count);
            foreach (KeyValuePair<int, PowerNetworkDraft> pair in byRoot)
            {
                drafts.Add(pair.Value);
            }

            drafts.Sort(CompareDrafts);
            return drafts;
        }

        private static void AddSources(
            List<PowerNode> sources,
            PowerUnionFind union,
            Dictionary<int, PowerNetworkDraft> byRoot)
        {
            for (int i = 0; i < sources.Count; i++)
            {
                int root = union.Find(i);
                PowerNetworkDraft draft;
                if (!byRoot.TryGetValue(root, out draft))
                {
                    draft = new PowerNetworkDraft(sources[i].Id);
                    byRoot[root] = draft;
                }

                draft.SourceIndices.Add(i);
            }
        }

        private static void AddPoles(
            int sourceCount,
            List<PowerNode> poles,
            int[] hops,
            PowerTuning tuning,
            PowerUnionFind union,
            Dictionary<int, PowerNetworkDraft> byRoot)
        {
            for (int p = 0; p < poles.Count; p++)
            {
                if (!PowerLinkRules.IsLive(hops[p], tuning))
                {
                    continue;
                }

                PowerNetworkDraft draft;
                if (!byRoot.TryGetValue(union.Find(sourceCount + p), out draft))
                {
                    continue;
                }

                draft.PoleIndices.Add(p);
            }
        }

        private static int CompareDrafts(PowerNetworkDraft left, PowerNetworkDraft right)
        {
            return string.CompareOrdinal(left.Id, right.Id);
        }
    }
}
