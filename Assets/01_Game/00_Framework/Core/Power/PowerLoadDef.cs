// Immutable catalogue row for one power load piece.
namespace Zombera.Power
{
    public sealed class PowerLoadDef
    {
        public PowerLoadDef(string id, float watts, int shedRank)
        {
            Id = id ?? string.Empty;
            Watts = watts;
            ShedRank = shedRank;
        }

        public string Id { get; }

        public float Watts { get; }

        public int ShedRank { get; }
    }
}
