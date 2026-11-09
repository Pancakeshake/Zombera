// Mutable working node used only inside the builder; callers never see it.
namespace Zombera.Power
{
    internal sealed class PowerNode
    {
        public PowerNode(string id, float x, float z)
        {
            Id = id ?? string.Empty;
            X = x;
            Z = z;
            HasPosition = !double.IsNaN(X) && !double.IsInfinity(X) && !double.IsNaN(Z) && !double.IsInfinity(Z);
            NetworkIndex = -1;
            Hop = -1;
            State = PowerLoadState.Unlinked;
        }

        public string Id { get; }

        public double X { get; }

        public double Z { get; }

        public bool HasPosition { get; }

        public double RatedWatts { get; set; }

        public double RangeMeters { get; set; }

        public bool Running { get; set; }

        public double Watts { get; set; }

        public int ShedRank { get; set; }

        public bool SwitchedOn { get; set; }

        public int Hop { get; set; }

        public int NetworkIndex { get; set; }

        public PowerLoadState State { get; set; }
    }
}
