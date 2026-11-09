// Immutable snapshot of one built power network: members, totals and the loads it sheds.
namespace Zombera.Power
{
    using System.Collections.Generic;

    public sealed class PowerNetwork
    {
        internal PowerNetwork(
            string id,
            IReadOnlyList<string> sourceIds,
            IReadOnlyList<string> poleIds,
            IReadOnlyList<string> loadIds,
            IReadOnlyList<string> shedLoadIds,
            double availableWatts,
            double demandWatts,
            double usedWatts,
            bool overloaded)
        {
            Id = id ?? string.Empty;
            SourceIds = Copy(sourceIds);
            PoleIds = Copy(poleIds);
            LoadIds = Copy(loadIds);
            ShedLoadIds = Copy(shedLoadIds);
            AvailableWatts = availableWatts;
            DemandWatts = demandWatts;
            UsedWatts = usedWatts;
            Overloaded = overloaded;
        }

        public string Id { get; }

        public IReadOnlyList<string> SourceIds { get; }

        public IReadOnlyList<string> PoleIds { get; }

        public IReadOnlyList<string> LoadIds { get; }

        public IReadOnlyList<string> ShedLoadIds { get; }

        public double AvailableWatts { get; }

        public double DemandWatts { get; }

        public double UsedWatts { get; }

        public bool Overloaded { get; }

        private static IReadOnlyList<string> Copy(IReadOnlyList<string> ids)
        {
            if (ids == null || ids.Count == 0)
            {
                return new string[0];
            }

            var copy = new string[ids.Count];
            for (int i = 0; i < ids.Count; i++)
            {
                copy[i] = ids[i] ?? string.Empty;
            }

            return copy;
        }
    }
}
