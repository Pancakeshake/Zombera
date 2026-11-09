// Public entry point: sanitise the request rows, build networks, attach loads, shed and compose the result.
namespace Zombera.Power
{
    using System.Collections.Generic;

    public static class PowerNetworkBuilder
    {
        public static PowerGridState Build(
            IReadOnlyList<PowerSourceInput> sources,
            IReadOnlyList<PowerPoleInput> poles,
            IReadOnlyList<PowerLoadInput> loads,
            PowerTuning tuning)
        {
            PowerTuning effectiveTuning = tuning ?? PowerTuning.Default;
            PowerAcceptRules.Accepted accepted = PowerAcceptRules.Accept(sources, poles, loads);
            int[] hops = PowerLinkRules.ComputePoleHops(accepted.Sources, accepted.Poles, effectiveTuning);
            List<PowerNetworkDraft> drafts =
                PowerNetworkGrouping.Group(accepted.Sources, accepted.Poles, hops, effectiveTuning);

            BindNetworks(accepted, drafts);
            PowerLoadRules.AttachAll(accepted.Loads, accepted.Sources, accepted.Poles, hops, effectiveTuning, drafts);
            PowerShedRules.Apply(accepted.Sources, accepted.Loads, drafts);
            return Compose(accepted, drafts);
        }

        private static void BindNetworks(PowerAcceptRules.Accepted accepted, List<PowerNetworkDraft> drafts)
        {
            for (int d = 0; d < drafts.Count; d++)
            {
                PowerNetworkDraft draft = drafts[d];
                for (int i = 0; i < draft.SourceIndices.Count; i++)
                {
                    PowerNode source = accepted.Sources[draft.SourceIndices[i]];
                    source.NetworkIndex = d;
                    if (source.Running)
                    {
                        draft.HasRunningSource = true;
                    }
                }

                for (int i = 0; i < draft.PoleIndices.Count; i++)
                {
                    accepted.Poles[draft.PoleIndices[i]].NetworkIndex = d;
                }
            }
        }

        private static PowerGridState Compose(PowerAcceptRules.Accepted accepted, List<PowerNetworkDraft> drafts)
        {
            var networks = new List<PowerNetwork>(drafts.Count);
            bool anyOverload = false;
            for (int d = 0; d < drafts.Count; d++)
            {
                PowerNetworkDraft draft = drafts[d];
                draft.LoadIds.Sort(System.StringComparer.Ordinal);
                networks.Add(new PowerNetwork(
                    draft.Id,
                    SelectIds(accepted.Sources, draft.SourceIndices),
                    SelectIds(accepted.Poles, draft.PoleIndices),
                    draft.LoadIds,
                    draft.ShedLoadIds,
                    draft.AvailableWatts,
                    draft.DemandWatts,
                    draft.UsedWatts,
                    draft.Overloaded));
                if (draft.Overloaded)
                {
                    anyOverload = true;
                }
            }

            var loads = new List<PowerLoadResult>(accepted.Loads.Count);
            for (int i = 0; i < accepted.Loads.Count; i++)
            {
                PowerNode load = accepted.Loads[i];
                string networkId = load.NetworkIndex >= 0 ? drafts[load.NetworkIndex].Id : string.Empty;
                loads.Add(new PowerLoadResult(load.Id, load.State, networkId, load.Watts));
            }

            var deadPoles = new List<string>();
            for (int i = 0; i < accepted.Poles.Count; i++)
            {
                if (accepted.Poles[i].NetworkIndex < 0)
                {
                    deadPoles.Add(accepted.Poles[i].Id);
                }
            }

            return new PowerGridState(networks, loads, deadPoles, accepted.RejectedIds, anyOverload);
        }

        private static List<string> SelectIds(List<PowerNode> nodes, List<int> indices)
        {
            var ids = new List<string>(indices.Count);
            for (int i = 0; i < indices.Count; i++)
            {
                ids.Add(nodes[indices[i]].Id);
            }

            return ids;
        }
    }
}
