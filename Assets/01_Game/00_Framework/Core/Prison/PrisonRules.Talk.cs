// Scope: recruitment talk chance, outcomes, join gate and tier starting resistance.
using System.Collections.Generic;

namespace Zombera.Prison
{
    /// <summary>Stateless prison rules. Every random decision goes through the supplied random source.</summary>
    public static partial class PrisonRules
    {
        private static readonly Dictionary<string, float> TierBaseResistance = BuildTierBaseResistance();

        /// <summary>Chance a talk starts well, raised by skill and lowered by resistance.</summary>
        public static float TalkSuccessChance(int talkerSkill, float resistance, PrisonTuning t)
        {
            var chance = t.TalkBaseChance + ((talkerSkill - resistance) / 100f);
            return Clamp(chance, t.TalkMinChance, t.TalkMaxChance);
        }

        /// <summary>Resolves one talk and applies its resistance and mood change.</summary>
        public static TalkOutcome ResolveTalk(
            ref PrisonerRecord r,
            int talkerSkill,
            PrisonTuning t,
            Zombera.Core.IRandomSource rng)
        {
            if (rng.NextFloat01() < TalkSuccessChance(talkerSkill, r.Resistance, t))
            {
                r.Resistance -= t.TalkSuccessBase + (t.TalkSuccessPerSkill * talkerSkill);
                r.Mood01 += t.TalkSuccessMoodGain;
                if (r.Mood01 > 1f)
                {
                    r.Mood01 = 1f;
                }

                ClampResistance(ref r);
                return TalkOutcome.Success;
            }

            if (rng.NextFloat01() < t.TalkBackfireShareOfFails)
            {
                r.Resistance += t.TalkBackfireGain;
                ClampResistance(ref r);
                return TalkOutcome.Backfire;
            }

            r.Resistance -= t.TalkFailDrop;
            ClampResistance(ref r);
            return TalkOutcome.Fail;
        }

        /// <summary>The pure join gate; the rank gate belongs to the recruit service.</summary>
        public static bool CanOfferJoin(in PrisonerRecord r, PrisonTuning t)
        {
            return r.Resistance <= t.JoinMaxResistance
                && r.Mood01 >= t.JoinMinMood
                && r.Hunger01 < t.JoinMaxHunger;
        }

        /// <summary>Starting resistance from tier, rank and traits; unknown tiers use 40.</summary>
        public static float StartingResistance(string tierId, PrisonRank rank, float traitModifier)
        {
            var value = 40f;
            if (tierId != null)
            {
                float mapped;
                if (TierBaseResistance.TryGetValue(tierId, out mapped))
                {
                    value = mapped;
                }
            }

            if (rank >= PrisonRank.Lieutenant)
            {
                value += 25f;
            }

            value += traitModifier;
            return Clamp(value, 0f, 100f);
        }

        private static Dictionary<string, float> BuildTierBaseResistance()
        {
            var map = new Dictionary<string, float>(System.StringComparer.Ordinal);
            map["bandit.amateur"] = 20f;
            map["bandit.thug"] = 35f;
            map["bandit.raider"] = 50f;
            map["survivor.deserter"] = 30f;
            map["survivor.group"] = 15f;
            map["ironhaven.resident"] = 15f;
            map["civilian"] = 15f;
            map["ironhaven.guard"] = 45f;
            map["police.officer"] = 55f;
            return map;
        }

        private static void ClampResistance(ref PrisonerRecord r)
        {
            if (r.Resistance < 0f)
            {
                r.Resistance = 0f;
            }
            else if (r.Resistance > 100f)
            {
                r.Resistance = 100f;
            }
        }
    }
}
