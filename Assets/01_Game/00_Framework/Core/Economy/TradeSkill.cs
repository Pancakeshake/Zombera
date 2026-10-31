// E, s, r, a and the clamped spread. Mirrors plan-check.py line for line.
using Zombera.Characters;

namespace Zombera.Economy
{
    public static class TradeSkill
    {
        public static double E(double level)
        {
            return SkillProgressionCurve.Eased((float)level);
        }

        public static double EffectiveSkill(double negotiation, double charm)
        {
            var tuning = EconomyTuning.Default;
            var skill = tuning.SkillNegotiationWeight * E(negotiation)
                + tuning.SkillCharmWeight * E(charm);
            return Clamp01(skill);
        }

        public static double NpcResistance(double npcNegotiation)
        {
            return EconomyTuning.Default.NpcResistanceScale * E(npcNegotiation);
        }

        public static double Attitude(double trust, double mood)
        {
            var tuning = EconomyTuning.Default;
            return 1.0
                - tuning.AttitudeTrustWeight * (trust / 100.0)
                - tuning.AttitudeMoodWeight * (mood / 100.0);
        }

        public static double Spread(
            double baseSpread,
            bool greedy,
            double negotiation,
            double charm,
            double npcNegotiation,
            double trust,
            double mood)
        {
            var tuning = EconomyTuning.Default;
            var traitAdjusted = greedy ? baseSpread * tuning.GreedySpreadMultiplier : baseSpread;
            var skill = EffectiveSkill(negotiation, charm);
            var spread = traitAdjusted
                * (1.0 - tuning.SpreadSkillReduction * skill)
                * (1.0 + NpcResistance(npcNegotiation))
                * Attitude(trust, mood);
            if (spread < tuning.SpreadMin)
            {
                return tuning.SpreadMin;
            }

            return spread > tuning.SpreadMax ? tuning.SpreadMax : spread;
        }

        public static double Spread(PlayerTradeSkills skills, TraderContext context)
        {
            return Spread(
                context.BaseSpread,
                context.Greedy,
                skills.Negotiation,
                skills.Charm,
                context.NpcNegotiation,
                context.Trust,
                context.Mood);
        }

        private static double Clamp01(double value)
        {
            if (value < 0.0)
            {
                return 0.0;
            }

            return value > 1.0 ? 1.0 : value;
        }
    }
}
