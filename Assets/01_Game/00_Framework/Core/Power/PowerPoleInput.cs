// Immutable request row for one power pole, handed to the network builder.
namespace Zombera.Power
{
    public sealed class PowerPoleInput
    {
        public PowerPoleInput(string id, float x, float z)
        {
            Id = id ?? string.Empty;
            X = x;
            Z = z;
        }

        public string Id { get; }

        public float X { get; }

        public float Z { get; }
    }
}
