// Load attachment: nearest reachable node, preferring networks that contain a running source, ties by id.
namespace Zombera.Power
{
    using System.Collections.Generic;

    internal static class PowerLoadRules
    {
        private struct LoadChoice
        {
            public int DraftIndex;
            public double DistanceSquared;
            public string NodeId;
            public bool InRunningNetwork;
        }

        public static void AttachAll(
            List<PowerNode> loads,
            List<PowerNode> sources,
            List<PowerNode> poles,
            int[] hops,
            PowerTuning tuning,
            List<PowerNetworkDraft> drafts)
        {
            for (int i = 0; i < loads.Count; i++)
            {
                Attach(loads[i], sources, poles, hops, tuning, drafts);
            }

            AssignBaseStates(loads);
        }

        private static void Attach(
            PowerNode load,
            List<PowerNode> sources,
            List<PowerNode> poles,
            int[] hops,
            PowerTuning tuning,
            List<PowerNetworkDraft> drafts)
        {
            if (!load.HasPosition)
            {
                load.NetworkIndex = -1;
                return;
            }

            var best = new LoadChoice { DraftIndex = -1 };
            for (int s = 0; s < sources.Count; s++)
            {
                ConsiderNode(load, sources[s], sources[s].RangeMeters, drafts, ref best);
            }

            for (int p = 0; p < poles.Count; p++)
            {
                if (!PowerLinkRules.IsLive(hops[p], tuning))
                {
                    continue;
                }

                ConsiderNode(load, poles[p], tuning.PoleRangeMeters, drafts, ref best);
            }

            if (best.DraftIndex < 0)
            {
                load.NetworkIndex = -1;
                return;
            }

            load.NetworkIndex = best.DraftIndex;
            drafts[best.DraftIndex].LoadIds.Add(load.Id);
        }

        private static void ConsiderNode(
            PowerNode load,
            PowerNode node,
            double range,
            List<PowerNetworkDraft> drafts,
            ref LoadChoice best)
        {
            if (node.NetworkIndex < 0)
            {
                return;
            }

            if (!PowerLinkRules.Within(load, node, range))
            {
                return;
            }

            bool preferred = drafts[node.NetworkIndex].HasRunningSource;
            double distance = PowerLinkRules.DistanceSquared(load, node);
            if (!IsBetter(distance, node.Id, preferred, best))
            {
                return;
            }

            best.DraftIndex = node.NetworkIndex;
            best.DistanceSquared = distance;
            best.NodeId = node.Id;
            best.InRunningNetwork = preferred;
        }

        private static bool IsBetter(double distance, string nodeId, bool preferred, LoadChoice best)
        {
            if (best.DraftIndex < 0)
            {
                return true;
            }

            if (preferred != best.InRunningNetwork)
            {
                return preferred;
            }

            if (distance < best.DistanceSquared)
            {
                return true;
            }

            if (distance > best.DistanceSquared)
            {
                return false;
            }

            return string.CompareOrdinal(nodeId, best.NodeId) < 0;
        }

        private static void AssignBaseStates(List<PowerNode> loads)
        {
            for (int i = 0; i < loads.Count; i++)
            {
                PowerNode load = loads[i];
                if (load.NetworkIndex < 0)
                {
                    load.State = PowerLoadState.Unlinked;
                    continue;
                }

                if (!load.SwitchedOn)
                {
                    load.State = PowerLoadState.SwitchedOff;
                }
            }
        }
    }
}
