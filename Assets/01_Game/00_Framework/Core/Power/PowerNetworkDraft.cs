// Mutable per-network draft the builder fills before the immutable snapshot is created.
namespace Zombera.Power
{
    using System.Collections.Generic;

    internal sealed class PowerNetworkDraft
    {
        public PowerNetworkDraft(string id)
        {
            Id = id ?? string.Empty;
            SourceIndices = new List<int>();
            PoleIndices = new List<int>();
            LoadIds = new List<string>();
            ShedLoadIds = new List<string>();
        }

        public string Id { get; }

        public List<int> SourceIndices { get; }

        public List<int> PoleIndices { get; }

        public List<string> LoadIds { get; }

        public List<string> ShedLoadIds { get; }

        public double AvailableWatts { get; set; }

        public double DemandWatts { get; set; }

        public double UsedWatts { get; set; }

        public bool Overloaded { get; set; }

        public bool HasRunningSource { get; set; }
    }
}
