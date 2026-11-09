// Immutable request row for one power source, handed to the network builder.
namespace Zombera.Power
{
    public sealed class PowerSourceInput
    {
        public PowerSourceInput(string id, float x, float z, float ratedWatts, float rangeMeters, bool running)
        {
            Id = id ?? string.Empty;
            X = x;
            Z = z;
            RatedWatts = ratedWatts;
            RangeMeters = rangeMeters;
            Running = running;
        }

        public string Id { get; }

        public float X { get; }

        public float Z { get; }

        public float RatedWatts { get; }

        public float RangeMeters { get; }

        public bool Running { get; }
    }
}
