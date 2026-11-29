using Zombera.Combat;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Pure deterministic dismemberment rules for lethal and heavy combat hits.
    ///     Zero UnityEngine runtime calls so EditMode tests exercise every branch directly.
    /// </summary>
    public static class ModularCombatGoreRules
    {
        public const float LethalCritHeadChance = 0.75f;
        public const float LethalNormalChance = 0.35f;

        /// <summary>
        ///     Decides which <see cref="DismemberZone"/> (if any) should be severed by a confirmed combat hit.
        ///     Requires a lethal hit (<paramref name="defenderIsDead"/>) and respects <paramref name="goreLevel"/>.
        /// </summary>
        public static DismemberZone EvaluateLethalSever(
            bool defenderIsDead,
            bool isCritical,
            bool isHeavyOrEdged,
            CombatReactionArea reactionArea,
            int goreLevel,
            float roll01)
        {
            if (!defenderIsDead || goreLevel <= 0) return DismemberZone.None;

            var threshold = (isCritical || isHeavyOrEdged) ? LethalCritHeadChance : LethalNormalChance;
            if (goreLevel == 1) threshold *= 0.45f;
            if (roll01 >= threshold) return DismemberZone.None;

            return MapReactionAreaToZone(reactionArea, roll01);
        }

        public static DismemberZone MapReactionAreaToZone(CombatReactionArea area, float tieBreak01)
        {
            switch (area)
            {
                case CombatReactionArea.Head:
                    return DismemberZone.Head;
                case CombatReactionArea.ShoulderLeft:
                    return DismemberZone.LeftArm;
                case CombatReactionArea.ShoulderRight:
                    return DismemberZone.RightArm;
                case CombatReactionArea.Legs:
                    return tieBreak01 < 0.5f ? DismemberZone.LeftLeg : DismemberZone.RightLeg;
                case CombatReactionArea.Chest:
                case CombatReactionArea.Stomach:
                default:
                    return tieBreak01 < 0.5f ? DismemberZone.Head : DismemberZone.RightArm;
            }
        }
    }
}
