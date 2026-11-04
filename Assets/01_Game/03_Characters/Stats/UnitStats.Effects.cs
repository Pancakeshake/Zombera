using UnityEngine;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        public bool IsHeavyCarry(float carryRatio01)
        {
            return Mathf.Clamp01(carryRatio01) >= heavyCarryThreshold01;
        }

        // ── Strength (attribute) ─────────────────────────────────────────────────────────────

        public float ApplyStrengthDamageScaling(float baseDamage)
        {
            return Mathf.Max(0f, baseDamage) * GetStrengthDamageMultiplier();
        }

        public float GetStrengthDamageMultiplier()
        {
            // P2 / PLAN §4: lerp(1, 2, Eased(GetStatValue(Strength))), bonus-aware and on the shared curve.
            // The body multiplier is applied here, at the read, so a recovered body restores the number.
            var strength01 = SkillProgressionCurve.Eased(GetStatValue(UnitStatKey.Strength));
            return Mathf.Lerp(1f, strengthDamageMultiplierAtLevel100, strength01) * _bodyEffects.StrengthMul;
        }

        public float GetStrengthKnockbackChanceBonus()
        {
            return Mathf.Lerp(0f, strengthKnockbackChanceBonusAtLevel100, StatT(UnitStatKey.Strength));
        }

        // ── Constitution (attribute) ─────────────────────────────────────────────────────────

        /// <summary>
        ///     Incoming-damage reduction, derived from Constitution plus (once wired) armour.
        /// </summary>
        /// <remarks>
        ///     Toughness is no longer a leveled stat. It previously earned XP from
        ///     <c>damage * toughnessRate</c>, i.e. being shot made you tougher, which is backwards:
        ///     nobody practises being tough. The effect is unchanged and still tuned by
        ///     <c>toughnessDamageReductionAtLevel100</c>; only its source moved to Constitution.
        /// </remarks>
        public float GetToughnessDamageReduction()
        {
            return Mathf.Lerp(0f, toughnessDamageReductionAtLevel100, StatT(UnitStatKey.Constitution));
        }

        public float ApplyToughnessDamageReduction(float incomingDamage)
        {
            var reduction = GetToughnessDamageReduction();
            return Mathf.Max(0f, incomingDamage * (1f - reduction));
        }

        // ── Agility (attribute) ──────────────────────────────────────────────────────────────

        public float GetAgilityMoveSpeedMultiplier()
        {
            return (1f + Mathf.Lerp(0f, agilityMoveSpeedBonusAtLevel100, StatT(UnitStatKey.Agility)))
                   * _bodyEffects.MoveMul;
        }

        public float GetAgilityDodgeChance()
        {
            return Mathf.Lerp(0f, agilityDodgeBonusAtLevel100, StatT(UnitStatKey.Agility));
        }

        // ── Endurance (attribute) ────────────────────────────────────────────────────────────

        public float GetEnduranceStaminaMultiplier()
        {
            return (1f + Mathf.Lerp(0f, enduranceStaminaBonusAtLevel100, StatT(UnitStatKey.Endurance)))
                   * _bodyEffects.StaminaMul;
        }

        public float GetEnduranceRegenMultiplier()
        {
            return 1f + Mathf.Lerp(0f, enduranceRegenBonusAtLevel100, StatT(UnitStatKey.Endurance));
        }

        /// <summary>
        ///     Multiplier on how long this unit can work before fatigue forces a break.
        /// </summary>
        /// <remarks>
        ///     Endurance's second axis, and the one that makes it more than "the stamina stat". It is
        ///     the intended hook for work-task duration in <c>WorkManager</c>; Endurance currently
        ///     reaches gameplay only through stamina regen.
        /// </remarks>
        public float GetEnduranceWorkUptimeMultiplier()
        {
            return 1f + Mathf.Lerp(0f, enduranceStaminaBonusAtLevel100, StatT(UnitStatKey.Endurance));
        }

        // ── Perception (attribute) ───────────────────────────────────────────────────────────

        /// <summary>How much further out this unit notices threats. Mirror of Stealth's reduction.</summary>
        public float GetPerceptionDetectionMultiplier()
        {
            return 1f + Mathf.Lerp(0f, perceptionDetectionBonusAtLevel100, StatT(UnitStatKey.Perception));
        }

        /// <summary>Accuracy contribution from awareness, distinct from Shooting's weapon handling.</summary>
        public float GetPerceptionAimBonus()
        {
            return Mathf.Lerp(0f, perceptionAimBonusAtLevel100, StatT(UnitStatKey.Perception));
        }

        // ── Shooting / Melee (skills) ────────────────────────────────────────────────────────

        public float ApplyShootingDamageScaling(float baseDamage)
        {
            var t = StatT(UnitStatKey.Shooting);
            return Mathf.Max(0f, baseDamage) * Mathf.Lerp(1f, shootingDamageMultiplierAtLevel100, t);
        }

        public float GetShootingEffectiveRangeMultiplier()
        {
            return 1f + Mathf.Lerp(0f, shootingRangeBonusAtLevel100, StatT(UnitStatKey.Shooting));
        }

        public float GetShootingHitChanceBonus()
        {
            return Mathf.Lerp(0f, shootingHitChanceBonusAtLevel100, StatT(UnitStatKey.Shooting));
        }

        public float ApplyMeleeDamageScaling(float baseDamage)
        {
            var t = StatT(UnitStatKey.Melee);
            return Mathf.Max(0f, baseDamage) * Mathf.Lerp(1f, meleeDamageMultiplierAtLevel100, t);
        }

        public float GetMeleeAttackSpeedMultiplier()
        {
            return 1f + Mathf.Lerp(0f, meleeAttackSpeedBonusAtLevel100, StatT(UnitStatKey.Melee));
        }

        public float GetMeleeKnockbackChance()
        {
            return Mathf.Lerp(0f, meleeKnockbackChanceAtLevel100, StatT(UnitStatKey.Melee));
        }

        // ── Medical (skill) ──────────────────────────────────────────────────────────────────

        public float GetMedicalHealMultiplier()
        {
            return 1f + Mathf.Lerp(0f, medicalHealBonusAtLevel100, StatT(UnitStatKey.Medical));
        }

        // ── Engineering / Crafting (skills) ──────────────────────────────────────────────────

        /// <summary>Structures: build placement speed.</summary>
        public float GetEngineeringBuildSpeedMultiplier()
        {
            return 1f + Mathf.Lerp(0f, engineeringBuildSpeedBonusAtLevel100, StatT(UnitStatKey.Engineering));
        }

        /// <summary>
        ///     Items at a station. Split out of Engineering, which previously drove both construction
        ///     and crafting despite <c>CraftingWorkTaskProvider</c> being a separate work source.
        /// </summary>
        public float GetCraftingSpeedMultiplier()
        {
            return 1f + Mathf.Lerp(0f, craftingSpeedBonusAtLevel100, StatT(UnitStatKey.Crafting));
        }

        /// <summary>Chance of a higher-quality result. Unconsumed until item quality exists.</summary>
        public float GetCraftingQualityBonus()
        {
            return Mathf.Lerp(0f, craftingQualityBonusAtLevel100, StatT(UnitStatKey.Crafting));
        }

        // ── Cooking (skill) ──────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Nutrition multiplier on prepared food. Unconsumed: there is no food or hunger system
        ///     yet, so <c>RecordMealConsumed</c> also has no call sites.
        /// </summary>
        public float GetCookingNutritionMultiplier()
        {
            return 1f + Mathf.Lerp(0f, cookingNutritionBonusAtLevel100, StatT(UnitStatKey.Cooking));
        }

        /// <summary>Reduces food-poisoning risk. Unconsumed until a food system exists.</summary>
        public float GetCookingPoisonResistance()
        {
            return Mathf.Lerp(0f, cookingPoisonResistAtLevel100, StatT(UnitStatKey.Cooking));
        }

        // ── Scavenging (skill) ───────────────────────────────────────────────────────────────

        public float GetScavengingLootMultiplier()
        {
            return 1f + Mathf.Lerp(0f, scavengingLootBonusAtLevel100, StatT(UnitStatKey.Scavenging));
        }

        // ── Stealth (skill) ──────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Detection-radius reduction from Stealth.
        /// </summary>
        /// <remarks>
        ///     DECLARED BUT UNCONSUMED BY GAMEPLAY. Its only caller is a tooltip string in
        ///     <c>SquadTabUnitStatsController</c>. The reason is upstream: there is no
        ///     <c>EnemySensor</c> class in this project, so nothing performs a detection test for it
        ///     to modify — <c>docs/attributes.md</c> referenced one that does not exist. Stealth's
        ///     only live effect today is crouch/crawl move speed.
        /// </remarks>
        public float GetStealthDetectionRadiusMultiplier()
        {
            return 1f - Mathf.Lerp(0f, stealthDetectionRadiusReductionAtLevel100, StatT(UnitStatKey.Stealth));
        }

        /// <summary>
        ///     Detection multiplier from posture alone.
        /// </summary>
        /// <remarks>
        ///     DECLARED BUT UNCONSUMED — zero callers anywhere in the project, which also makes
        ///     <c>crouchDetectionMultiplier</c> and <c>crawlDetectionMultiplier</c> unreachable. Kept
        ///     rather than deleted because it is the correct half of a stealth system that is missing
        ///     its other half (the sensor), and deleting it would remove the only written record of
        ///     the intended posture numbers.
        /// </remarks>
        public float GetPostureDetectionMultiplier()
        {
            return CurrentPosture switch
            {
                PostureState.Crouching => crouchDetectionMultiplier,
                PostureState.Crawling => crawlDetectionMultiplier,
                _ => 1f
            };
        }

        private float GetPostureSpeedMultiplier()
        {
            var t = StatT(UnitStatKey.Stealth);
            return CurrentPosture switch
            {
                PostureState.Crouching => Mathf.Lerp(crouchSpeedAtLevel1, crouchSpeedAtLevel100, t),
                PostureState.Crawling => Mathf.Lerp(crawlSpeedAtLevel1, crawlSpeedAtLevel100, t),
                _ => 1f
            };
        }

        public float SetPostureState(PostureState state)
        {
            CurrentPosture = state;
            return GetPostureSpeedMultiplier();
        }

        private float GetPostureStealthXpMultiplier()
        {
            return CurrentPosture switch
            {
                PostureState.Crouching => crouchStealthXpMultiplier,
                PostureState.Crawling => crawlStealthXpMultiplier,
                _ => 1f
            };
        }

        // ── Vigilance (skill) ────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Watch duty: how far out a posted sentry acquires a threat.
        /// </summary>
        /// <remarks>
        ///     Unconsumed. <c>WorkJobType.Guarding</c> exists in the enum and in the UI, but it has no
        ///     <c>IWorkTaskProvider</c>, so it is rejected in four independent places before reaching
        ///     a worker — the job cannot be assigned at all today.
        /// </remarks>
        public float GetVigilanceSpotRangeMultiplier()
        {
            return 1f + Mathf.Lerp(0f, vigilanceSpotRangeBonusAtLevel100, StatT(UnitStatKey.Vigilance));
        }

        /// <summary>Shortens the delay before a sentry reacts. Unconsumed — see the note above.</summary>
        public float GetVigilanceReactionMultiplier()
        {
            return 1f - Mathf.Lerp(0f, vigilanceReactionBonusAtLevel100, StatT(UnitStatKey.Vigilance));
        }

        // ── Negotiation (skill) ──────────────────────────────────────────────────────────────

        /// <summary>
        ///     Multiplier on standing gained from a faction interaction.
        /// </summary>
        /// <remarks>
        ///     Unconsumed, but this one has a real sink waiting:
        ///     <c>FactionManager.AdjustStanding(factionId, delta, summary)</c> is live, and
        ///     <c>FactionCategory.Trader</c> factions are already seeded. The "TRADE STATUS" button in
        ///     <c>FactionsTabController</c> is a <c>Debug.Log</c> stub — there is no trade system.
        /// </remarks>
        public float GetNegotiationStandingGainMultiplier()
        {
            return 1f + Mathf.Lerp(0f, negotiationStandingGainBonusAtLevel100, StatT(UnitStatKey.Negotiation));
        }

        /// <summary>Improves buy/sell prices. Unconsumed until a trade system exists.</summary>
        public float GetNegotiationPriceMultiplier()
        {
            return 1f - Mathf.Lerp(0f, negotiationPriceBonusAtLevel100, StatT(UnitStatKey.Negotiation));
        }

        // ── Mechanics (skill) ────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Repair speed for vehicles, generators and turrets.
        /// </summary>
        /// <remarks>
        ///     Unconsumed, and this is the weakest of the appended set: there is no runtime vehicle
        ///     controller, no power grid, and no turret — power-line geometry is decorative
        ///     world-build only, and the single occurrence of "powered" in gameplay code is a log
        ///     string in <c>CraftingService</c>.
        /// </remarks>
        public float GetMechanicsRepairSpeedMultiplier()
        {
            return 1f + Mathf.Lerp(0f, mechanicsRepairSpeedBonusAtLevel100, StatT(UnitStatKey.Mechanics));
        }

        /// <summary>Reduces repair material cost. Unconsumed — see the note above.</summary>
        public float GetMechanicsRepairCostMultiplier()
        {
            return 1f - Mathf.Lerp(0f, mechanicsRepairCostReductionAtLevel100, StatT(UnitStatKey.Mechanics));
        }

        // ── Leadership (skill) ───────────────────────────────────────────────────────────────

        /// <summary>
        ///     Extra squad members this unit can lead.
        /// </summary>
        /// <remarks>
        ///     Unconsumed, and it cannot be consumed as written: <c>SquadManager.RegisterMember</c>
        ///     adds unconditionally and there is no squad-size cap anywhere in the project. Wiring
        ///     this means introducing a cap first.
        /// </remarks>
        public float GetLeadershipSquadSizeBonus()
        {
            return Mathf.Lerp(0f, leadershipSquadSizeBonusAtLevel100, StatT(UnitStatKey.Leadership));
        }

        /// <summary>
        ///     Widens this unit's morale/command aura. Unconsumed: morale was deliberately removed
        ///     (<c>docs/attributes.md</c>), and the only surviving <c>morale</c> field is read by
        ///     recruitment rolls alone.
        /// </summary>
        public float GetLeadershipAuraRadiusMultiplier()
        {
            return 1f + Mathf.Lerp(0f, leadershipAuraRadiusBonusAtLevel100, StatT(UnitStatKey.Leadership));
        }

        // ── Carry / encumbrance ──────────────────────────────────────────────────────────────

        public float GetEncumbranceSpeedMultiplier(float carryRatio01)
        {
            var ratio = Mathf.Clamp01(carryRatio01);
            if (ratio < heavyCarryThreshold01) return 1f;
            var overload = Mathf.InverseLerp(heavyCarryThreshold01, 1f, ratio);
            return 1f - Mathf.Lerp(0f, encumbranceSpeedPenaltyMax, overload);
        }
    }
}
