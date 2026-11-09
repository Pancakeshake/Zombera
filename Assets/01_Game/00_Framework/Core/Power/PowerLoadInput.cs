// Immutable request row for one power load, handed to the network builder.
namespace Zombera.Power
{
    public sealed class PowerLoadInput
    {
        public PowerLoadInput(string id, float x, float z, float watts, int shedRank, bool switchedOn)
        {
            Id = id ?? string.Empty;
            X = x;
            Z = z;
            Watts = watts;
            ShedRank = shedRank;
            SwitchedOn = switchedOn;
        }

        public string Id { get; }

        public float X { get; }

        public float Z { get; }

        public float Watts { get; }

        public int ShedRank { get; }

        public bool SwitchedOn { get; }
    }
}
