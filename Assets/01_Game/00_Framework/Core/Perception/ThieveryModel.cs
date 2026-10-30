// Thieving outcome math: the pickpocket skill contest, the container/burglary v1 rule, witness
// detection and seeded pocket loot.
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Perception
{
    public static class ThieveryModel
    {
        /// <summary>How much of witness detection thieving skill removes at level 100.</summary>
        public const float WitnessDetectSkillReduction = 0.5f;

        /// <summary>Chance that the act itself succeeds, before any roll.</summary>
        public static float SuccessChance(in TheftContext c, PerceptionTuning t)
        {
            return c.Kind == TheftKind.Pickpocket ? PickpocketChance(in c, t) : LegacyChance(in c, t);
        }

        /// <summary>Witness detection multiplier from thieving skill: 1 at level 1, 0.5 at level 100.</summary>
        public static float WitnessDetectMultiplier(int thievingLevel)
        {
            return 1f - WitnessDetectSkillReduction * SkillProgressionCurve.Eased(thievingLevel);
        }

        /// <summary>Chance that a witness notices the act; a failed attempt is easier to spot.</summary>
        public static float DetectChance(in TheftContext c, bool failed, PerceptionTuning t)
        {
            float detect = t.TheftWitnessDetectScale
                * PerceptionMath.Clamp01(c.BestWitnessVisibility01)
                * WitnessDetectMultiplier(c.ThievingLevel);
            if (failed) detect += t.TheftFailDetectBonus;
            return PerceptionMath.Clamp01(detect);
        }

        /// <summary>Two RNG draws: success first, then detection. Owned-house acts are legal and free.</summary>
        public static TheftOutcome Resolve(in TheftContext c, IRandomSource rng, PerceptionTuning t)
        {
            if (c.PlayerOwnedHouse && c.Kind != TheftKind.Pickpocket)
            {
                return new TheftOutcome
                {
                    Success = true,
                    Detected = false,
                    IsCrime = false,
                    SuccessChance = 1f,
                    DetectChance = 0f,
                    NoiseRadius = t.TheftNoiseRadiusContainer,
                    ThievingXp = 0f
                };
            }

            float successChance = SuccessChance(in c, t);
            bool success = rng.NextFloat01() < successChance;
            float detectChance = DetectChance(in c, !success, t);
            bool detected = rng.NextFloat01() < detectChance;
            bool pickpocketFailed = c.Kind == TheftKind.Pickpocket && !success;

            return new TheftOutcome
            {
                Success = success,
                Detected = detected,
                IsCrime = true,
                VictimAlerted = pickpocketFailed,
                SuccessChance = successChance,
                DetectChance = detectChance,
                NoiseRadius = BaseNoiseRadius(c.Kind, t) * (success ? 1f : 2f),
                ShoutRadius = pickpocketFailed ? t.PickpocketFailShoutRadius : 0f,
                ThievingXp = success ? t.ThievingXpSuccess : t.ThievingXpFail
            };
        }

        /// <summary>Stable per-person pocket-loot seed; world seed separates save games.</summary>
        public static uint PocketSeed(int personId, int worldSeed)
        {
            unchecked
            {
                uint hash = (uint)personId * 0x9E3779B1u;
                hash ^= (uint)worldSeed * 0x85EBCA77u + 0x165667B1u;
                hash ^= hash >> 15;
                hash *= 0x2C1B3C6Du;
                hash ^= hash >> 12;
                hash *= 0x297A2D39u;
                hash ^= hash >> 15;
                return hash;
            }
        }

        /// <summary>Pickpocket chance bonus from thieving skill, in [0, PickpocketThiefWeight].</summary>
        public static float PickpocketSkillBonus(int thievingLevel, PerceptionTuning t)
        {
            return t.PickpocketThiefWeight * SkillProgressionCurve.Eased(thievingLevel);
        }

        /// <summary>v2 skill contest: thief skill vs victim perception, light, position, crowd, awareness.</summary>
        private static float PickpocketChance(in TheftContext c, PerceptionTuning t)
        {
            if (c.VictimAwareness == AwarenessState.Alerted) return 0f;

            float chance = t.PickpocketBase
                + PickpocketSkillBonus(c.ThievingLevel, t)
                - t.PickpocketPerceptionWeight * SkillProgressionCurve.Eased(c.VictimPerceptionLevel)
                + t.PickpocketDarknessWeight * (1f - PerceptionMath.Clamp01(c.Light01));
            chance += PositionBonus(in c, t);
            chance -= AwarenessPenalty(c.VictimAwareness, t);
            return PerceptionMath.Clamp01(chance);
        }

        private static float PositionBonus(in TheftContext c, PerceptionTuning t)
        {
            float bonus = 0f;
            if (c.ThiefBehindVictim) bonus += t.PickpocketBehindBonus;
            if (c.ThiefCrouched) bonus += t.PickpocketCrouchBonus;
            int bystanders = c.BystandersNearVictim;
            if (bystanders > t.PickpocketBystanderMax) bystanders = t.PickpocketBystanderMax;
            if (bystanders > 0) bonus += bystanders * t.PickpocketBystanderBonus;
            return bonus;
        }

        private static float AwarenessPenalty(AwarenessState state, PerceptionTuning t)
        {
            switch (state)
            {
                case AwarenessState.Suspicious: return t.PickpocketSuspiciousPenalty;
                case AwarenessState.Searching: return t.PickpocketSearchingPenalty;
                default: return 0f;
            }
        }

        /// <summary>Container/burglary chance bonus from thieving skill, in [0, TheftSkillBonusAt100].</summary>
        public static float TheftSkillBonus(int thievingLevel, PerceptionTuning t)
        {
            return t.TheftSkillBonusAt100 * SkillProgressionCurve.Eased(thievingLevel);
        }

        /// <summary>Container / burglary keep the v1 shape, on the shared eased skill curve and without a cap.</summary>
        private static float LegacyChance(in TheftContext c, PerceptionTuning t)
        {
            float chance = BaseSuccess(c.Kind, t) + TheftSkillBonus(c.ThievingLevel, t);
            chance *= 1f - t.TheftAwarenessPenalty * AwarenessFraction(c.VictimAwareness, t);
            chance += t.TheftDarknessBonus * (1f - PerceptionMath.Clamp01(c.Light01));
            return PerceptionMath.Clamp01(chance);
        }

        /// <summary>Meter fraction represented by an awareness state.</summary>
        private static float AwarenessFraction(AwarenessState state, PerceptionTuning t)
        {
            switch (state)
            {
                case AwarenessState.Suspicious: return t.SuspiciousThreshold;
                case AwarenessState.Searching: return t.SearchingThreshold;
                case AwarenessState.Alerted: return 1f;
                default: return 0f;
            }
        }

        private static float BaseSuccess(TheftKind kind, PerceptionTuning t)
        {
            switch (kind)
            {
                case TheftKind.Pickpocket: return t.TheftBaseSuccessPickpocket;
                case TheftKind.Container: return t.TheftBaseSuccessContainer;
                case TheftKind.Burglary: return t.TheftBaseSuccessBurglary;
                default: return 0f;
            }
        }

        private static float BaseNoiseRadius(TheftKind kind, PerceptionTuning t)
        {
            switch (kind)
            {
                case TheftKind.Pickpocket: return t.TheftNoiseRadiusPickpocket;
                case TheftKind.Container: return t.TheftNoiseRadiusContainer;
                case TheftKind.Burglary: return t.TheftNoiseRadiusBurglary;
                default: return 0f;
            }
        }
    }
}
