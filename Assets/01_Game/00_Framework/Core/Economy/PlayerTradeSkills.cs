// The player's two trade skills, kept separate from the NPC context.
namespace Zombera.Economy
{
    public readonly struct PlayerTradeSkills
    {
        public readonly double Negotiation;
        public readonly double Charm;

        public PlayerTradeSkills(double negotiation, double charm)
        {
            Negotiation = negotiation;
            Charm = charm;
        }

        public static PlayerTradeSkills Level(int level)
        {
            return new PlayerTradeSkills(level, level);
        }
    }
}
