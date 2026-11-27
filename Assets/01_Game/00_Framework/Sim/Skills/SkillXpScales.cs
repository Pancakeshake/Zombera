using Zombera.Core.Population;

namespace Zombera.Characters
{
    /// <summary>Per-skill XP scales; owner chats add their scale here (PLAN §10a).</summary>
    public static class SkillXpScales
    {
        public const double DefaultScale = SkillXpCost.XpCostScale;
        public const double NegotiationScale = 5.0;

        /// <summary>Scale for <paramref name="statKey"/>; everything but Negotiation uses the default.</summary>
        public static double ScaleFor(int statKey)
        {
            return statKey == PersonStatKeys.Negotiation ? NegotiationScale : DefaultScale;
        }
    }
}
