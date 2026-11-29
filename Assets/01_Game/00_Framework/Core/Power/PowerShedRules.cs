// Fixed-order load shedding per network: rank ascending then id ordinal, never restoring an earlier shed load.
namespace Zombera.Power
{
    using System.Collections.Generic;

    internal static class PowerShedRules
    {
        public static void Apply(List<PowerNode> sources, List<PowerNode> loads, List<PowerNetworkDraft> drafts)
        {
            for (int d = 0; d < drafts.Count; d++)
            {
                ApplyDraft(sources, loads, drafts[d], d);
            }
        }

        private static void ApplyDraft(
            List<PowerNode> sources,
            List<PowerNode> loads,
            PowerNetworkDraft draft,
            int draftIndex)
        {
            draft.AvailableWatts = SumRated(sources, draft.SourceIndices);

            var switchedOn = new List<PowerNode>();
            for (int i = 0; i < loads.Count; i++)
            {
                PowerNode load = loads[i];
                if (load.NetworkIndex == draftIndex && load.SwitchedOn)
                {
                    switchedOn.Add(load);
                }
            }

            switchedOn.Sort(CompareShedOrder);
            draft.DemandWatts = SumWatts(switchedOn);
            if (draft.AvailableWatts == 0.0)
            {
                MarkAll(switchedOn, PowerLoadState.NoSource);
                draft.UsedWatts = 0.0;
                return;
            }

            double remaining = draft.DemandWatts;
            int shedCount = 0;
            while (remaining > draft.AvailableWatts && shedCount < switchedOn.Count)
            {
                PowerNode load = switchedOn[shedCount];
                load.State = PowerLoadState.Shed;
                draft.ShedLoadIds.Add(load.Id);
                remaining = remaining - load.Watts;
                shedCount++;
            }

            double used = 0.0;
            for (int i = shedCount; i < switchedOn.Count; i++)
            {
                switchedOn[i].State = PowerLoadState.Powered;
                used += switchedOn[i].Watts;
            }

            draft.UsedWatts = used;
            draft.Overloaded = shedCount > 0;
        }

        private static double SumRated(List<PowerNode> sources, List<int> sourceIndices)
        {
            double total = 0.0;
            for (int i = 0; i < sourceIndices.Count; i++)
            {
                PowerNode source = sources[sourceIndices[i]];
                if (source.Running)
                {
                    total = total + source.RatedWatts;
                }
            }

            return total;
        }

        private static double SumWatts(List<PowerNode> loads)
        {
            double total = 0.0;
            for (int i = 0; i < loads.Count; i++)
            {
                total = total + loads[i].Watts;
            }

            return total;
        }

        private static void MarkAll(List<PowerNode> loads, PowerLoadState state)
        {
            for (int i = 0; i < loads.Count; i++)
            {
                loads[i].State = state;
            }
        }

        private static int CompareShedOrder(PowerNode left, PowerNode right)
        {
            int byRank = left.ShedRank.CompareTo(right.ShedRank);
            if (byRank != 0)
            {
                return byRank;
            }

            return string.CompareOrdinal(left.Id, right.Id);
        }
    }
}
