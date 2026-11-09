// Immutable catalogue row for one power source piece.
namespace Zombera.Power
{
    public sealed class PowerSourceDef
    {
        public PowerSourceDef(string id, float ratedWatts, float rangeMeters)
        {
            Id = id ?? string.Empty;
            RatedWatts = ratedWatts;
            RangeMeters = rangeMeters;
        }

        public string Id { get; }

        public float RatedWatts { get; }

        public float RangeMeters { get; }
    }
}
