using System;
using UnityEngine;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        // ── Level & experience storage ───────────────────────────────────────────────────────
        //
        // Keyed by UnitStatKey, the append-only persistence key, rather than by either tier.
        // UnitStatKey is the only enum that is safe to switch on here: the tier enums are expected
        // to be re-cut as the design moves, and a case missing from these switches must be a loud
        // failure rather than a silent miss.
        //
        // Every named switch below ends in a throw. The ref accessors' default arms first resolve a
        // table row, so an extended key returns its array element and every unknown key still throws.
        // TryGetProgressionParameters used to swallow that throw; see the note there.

        private ref int GetLevelRef(UnitStatKey key)
        {
            switch (key)
            {
                // Attributes (tier 1)
                case UnitStatKey.Strength: return ref strength;
                case UnitStatKey.Agility: return ref agility;
                case UnitStatKey.Constitution: return ref constitution;
                case UnitStatKey.Endurance: return ref endurance;
                case UnitStatKey.Perception: return ref perception;

                // Skills (tier 2)
                case UnitStatKey.Shooting: return ref shooting;
                case UnitStatKey.Melee: return ref melee;
                case UnitStatKey.Medical: return ref medical;
                case UnitStatKey.Engineering: return ref engineering;
                case UnitStatKey.Scavenging: return ref scavenging;
                case UnitStatKey.Stealth: return ref stealth;
                case UnitStatKey.Crafting: return ref crafting;
                case UnitStatKey.Cooking: return ref cooking;
                case UnitStatKey.Vigilance: return ref vigilance;
                case UnitStatKey.Negotiation: return ref negotiation;
                case UnitStatKey.Mechanics: return ref mechanics;
                case UnitStatKey.Leadership: return ref leadership;
                case UnitStatKey.Thieving: return ref thieving;
                case UnitStatKey.Takedown: return ref takedown;
                case UnitStatKey.Driving: return ref driving;

                // Retired slot, kept only so values 6-10 above did not shift. There is no stored
                // level to return: Toughness is derived from Constitution at read time.
                case UnitStatKey.Toughness:
                    throw new InvalidOperationException(
                        "UnitStatKey.Toughness is a reserved slot and has no stored level. " +
                        "Read the derived value from GetToughnessDamageReduction() instead.");

                default:
                    if (UnitStatCatalog.TryGetExtendedIndex(key, out var index))
                    {
                        EnsureExtendedStore();
                        return ref _extendedLevels[index];
                    }

                    throw new ArgumentOutOfRangeException(nameof(key));
            }
        }

        private ref float GetExperienceRef(UnitStatKey key)
        {
            switch (key)
            {
                case UnitStatKey.Strength: return ref strengthExperience;
                case UnitStatKey.Agility: return ref agilityExperience;
                case UnitStatKey.Constitution: return ref constitutionExperience;
                case UnitStatKey.Endurance: return ref enduranceExperience;
                case UnitStatKey.Perception: return ref perceptionExperience;

                case UnitStatKey.Shooting: return ref shootingExperience;
                case UnitStatKey.Melee: return ref meleeExperience;
                case UnitStatKey.Medical: return ref medicalExperience;
                case UnitStatKey.Engineering: return ref engineeringExperience;
                case UnitStatKey.Scavenging: return ref scavengingExperience;
                case UnitStatKey.Stealth: return ref stealthExperience;
                case UnitStatKey.Crafting: return ref craftingExperience;
                case UnitStatKey.Cooking: return ref cookingExperience;
                case UnitStatKey.Vigilance: return ref vigilanceExperience;
                case UnitStatKey.Negotiation: return ref negotiationExperience;
                case UnitStatKey.Mechanics: return ref mechanicsExperience;
                case UnitStatKey.Leadership: return ref leadershipExperience;
                case UnitStatKey.Thieving: return ref thievingExperience;
                case UnitStatKey.Takedown: return ref takedownExperience;
                case UnitStatKey.Driving: return ref drivingExperience;

                case UnitStatKey.Toughness:
                    throw new InvalidOperationException(
                        "UnitStatKey.Toughness is a reserved slot and accrues no experience.");

                default:
                    if (UnitStatCatalog.TryGetExtendedIndex(key, out var index))
                    {
                        EnsureExtendedStore();
                        return ref _extendedExperience[index];
                    }

                    throw new ArgumentOutOfRangeException(nameof(key));
            }
        }

        // ── Generic accessors ────────────────────────────────────────────────────────────────

        /// <summary>Raw level for any stat, including the tier-agnostic ones the UI iterates.</summary>
        public int GetStatLevel(UnitStatKey key)
        {
            return ReadLevel(key);
        }

        public int GetAttributeLevel(UnitAttributeType attribute)
        {
            return GetLevelRef(attribute.ToStatKey());
        }

        public float GetStatExperience(UnitStatKey key)
        {
            return ReadExperience(key);
        }

        // ── Progression constants ────────────────────────────────────────────────────────────

        private (float baseReq, float growth) GetProgressionConstants(UnitStatKey key)
        {
            var fallback = ResolveFallbackProgressionConstants(key);
            if (attributeConfiguration == null) return fallback;

            if (!attributeConfiguration.TryGetProgression(key, out var tuning)) return fallback;

            var baseReq = tuning.baseXpRequirement > 0f ? tuning.baseXpRequirement : fallback.baseReq;
            var growth = Mathf.Max(0f, tuning.growthPerLevel);
            return (baseReq, growth);
        }

        /// <summary>
        ///     Per-field inspector overrides for the stats that carry them, with a shared default for
        ///     everything else.
        /// </summary>
        /// <remarks>
        ///     The eleven original stats each had a dedicated serialized pair here. The appended stats
        ///     deliberately do <b>not</b>: their progression is authored in
        ///     <see cref="AttributeConfiguration" />, which is the data-driven layer designed for it,
        ///     and they fall back to one shared default until that asset is filled in. Adding twelve
        ///     more serialized pairs to this component would put tuning in two places for no gain.
        /// </remarks>
        private (float baseReq, float growth) ResolveFallbackProgressionConstants(UnitStatKey key)
        {
            switch (key)
            {
                case UnitStatKey.Strength: return (strengthXpBaseRequirement, strengthXpRequirementGrowthPerLevel);
                case UnitStatKey.Shooting: return (shootingXpBaseRequirement, shootingXpRequirementGrowthPerLevel);
                case UnitStatKey.Melee: return (meleeXpBaseRequirement, meleeXpRequirementGrowthPerLevel);
                case UnitStatKey.Medical: return (medicalXpBaseRequirement, medicalXpRequirementGrowthPerLevel);
                case UnitStatKey.Engineering: return (engineeringXpBaseRequirement, engineeringXpRequirementGrowthPerLevel);
                case UnitStatKey.Constitution: return (constitutionXpBaseRequirement, constitutionXpRequirementGrowthPerLevel);
                case UnitStatKey.Agility: return (agilityXpBaseRequirement, agilityXpRequirementGrowthPerLevel);
                case UnitStatKey.Endurance: return (enduranceXpBaseRequirement, enduranceXpRequirementGrowthPerLevel);
                case UnitStatKey.Scavenging: return (scavengingXpBaseRequirement, scavengingXpRequirementGrowthPerLevel);
                case UnitStatKey.Stealth: return (stealthXpBaseRequirement, stealthXpRequirementGrowthPerLevel);

                case UnitStatKey.Toughness:
                    throw new InvalidOperationException(
                        "UnitStatKey.Toughness is a reserved slot and has no progression curve.");

                // Appended stats — tuned through AttributeConfiguration, defaulted until authored.
                default: return (DefaultXpBaseRequirement, DefaultXpRequirementGrowthPerLevel);
            }
        }

        /// <summary>
        ///     True for the stats whose level feeds max health, so a level-up can recompute it.
        /// </summary>
        /// <remarks>
        ///     Both members are now tier-1 attributes. Toughness used to be a third contributor —
        ///     which is precisely why Constitution, Endurance and Toughness read as three names for
        ///     hit points. It contributes through Constitution now.
        /// </remarks>
        private static bool IsHealthScalingAttribute(UnitAttributeType attribute)
        {
            return attribute is UnitAttributeType.Strength or UnitAttributeType.Constitution;
        }

        /// <summary>
        ///     True when <paramref name="key" /> affects combat, used only to filter XP debug logging.
        /// </summary>
        private static bool IsCombatStat(UnitStatKey key)
        {
            return key switch
            {
                UnitStatKey.Strength => true,
                UnitStatKey.Shooting => true,
                UnitStatKey.Melee => true,
                UnitStatKey.Constitution => true,
                _ => false
            };
        }

        private static float SkillT(int skillValue)
        {
            return (Mathf.Clamp(skillValue, MinSkillLevel, MaxSkillLevel) - MinSkillLevel) /
                   (float)(MaxSkillLevel - MinSkillLevel);
        }

        /// <summary>Normalized 0-1 progression for any stat, for curve-driven effects.</summary>
        private float StatT(UnitStatKey key)
        {
            return SkillT(ReadLevel(key));
        }

        private bool TryGetProgressionParameters(
            UnitStatKey key,
            out int level,
            out float currentXp,
            out float baseReq,
            out float growthPerLevel)
        {
            // NOTE: this method used to wrap the switches in a bare try/catch that substituted
            // MinSkillLevel/0 on any exception, which turned the accessors' deliberate throws into a
            // silent degrade. Only the retired Toughness slot is expected to be absent, and it is
            // tested for explicitly.
            if (!UnitStatCatalog.IsTrainable(key))
            {
                level = MinSkillLevel;
                currentXp = 0f;
                baseReq = 0f;
                growthPerLevel = 0f;
                return false;
            }

            level = ReadLevel(key);
            currentXp = ReadExperience(key);
            var (b, g) = GetProgressionConstants(key);
            baseReq = b;
            growthPerLevel = g;
            return true;
        }

        // ── Activity rate selection ──────────────────────────────────────────────────────────

        private float ResolveXpActivityRate(AttributeXpRateKey key, float serializedRate, float defaultRate)
        {
            var fallback = serializedRate > 0f ? serializedRate : defaultRate;
            return attributeConfiguration != null
                ? attributeConfiguration.GetXpRate(key, fallback)
                : fallback;
        }

        private float GetStrengthWeightTrainingXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.StrengthWeightTrainingRep,
            strengthXpPerWeightTrainingRep,
            DefaultStrengthXpPerWeightTrainingRep);

        private float GetStrengthHeavyCarryXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.StrengthHeavyCarryPerMeter,
            strengthXpPerMeterHeavyCarry,
            DefaultStrengthXpPerMeterHeavyCarry);

        private float GetStrengthCombatHitXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.StrengthWeightedCombatHit,
            strengthXpPerWeightedCombatHit,
            DefaultStrengthXpPerWeightedCombatHit);

        private float GetConstitutionDamageXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.ConstitutionDamagePerPoint,
            constitutionXpPerDamagePoint,
            DefaultConstitutionXpPerDamagePoint);

        private float GetConstitutionMealXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.ConstitutionMeal,
            constitutionXpPerMeal,
            DefaultConstitutionXpPerMeal);

        private float GetConstitutionVitaminXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.ConstitutionVitamin,
            constitutionXpPerVitamin,
            DefaultConstitutionXpPerVitamin);

        private float GetShootingHitXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.ShootingHit,
            shootingXpPerRangedHit,
            DefaultShootingXpPerRangedHit);

        private float GetMeleeHitXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.MeleeHit,
            meleeXpPerHit,
            DefaultMeleeXpPerHit);

        private float GetAgilitySprintXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.AgilitySprintPerMeter,
            agilityXpPerMeterSprinted,
            DefaultAgilityXpPerMeterSprinted);

        private float GetEnduranceExertionXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.EnduranceExertionPerSecond,
            enduranceXpPerSecondExertion,
            DefaultEnduranceXpPerSecondExertion);

        private float GetMedicalHealXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.MedicalHealPerPoint,
            medicalXpPerHealPoint,
            DefaultMedicalXpPerHealPoint);

        private float GetEngineeringPieceXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.EngineeringPiecePlaced,
            engineeringXpPerPiecePlaced,
            DefaultEngineeringXpPerPiecePlaced);

        private float GetScavengingContainerXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.ScavengingContainer,
            scavengingXpPerContainer,
            DefaultScavengingXpPerContainer);

        private float GetStealthUndetectedXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.StealthUndetectedPerSecond,
            stealthXpPerSecondUndetected,
            DefaultStealthXpPerSecondUndetected);

        // Appended stats have no serialized per-field rate; the config asset is the tuner and the
        // const below is the fallback.

        private float GetPerceptionSpottingXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.PerceptionSpottingPerSecond, 0f, DefaultPerceptionXpPerSecondSpotting);

        private float GetCraftingItemXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.CraftingItemCompleted, 0f, DefaultCraftingXpPerItemCompleted);

        private float GetCookingMealXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.CookingMealPrepared, 0f, DefaultCookingXpPerMealPrepared);

        private float GetVigilanceWatchXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.VigilanceWatchPerSecond, 0f, DefaultVigilanceXpPerSecondWatch);

        private float GetNegotiationDealXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.NegotiationDealClosed, 0f, DefaultNegotiationXpPerDeal);

        private float GetMechanicsRepairXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.MechanicsRepairPerPoint, 0f, DefaultMechanicsXpPerRepairPoint);

        private float GetLeadershipOrderXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.LeadershipOrderIssued, 0f, DefaultLeadershipXpPerOrder);

        // Perception / stealth feature. The success and failure rates are separate keys so a
        // designer can retune one without moving the other.

        private float GetThievingSuccessXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.ThievingAttemptSuccess, 0f, DefaultThievingXpPerSuccess);

        private float GetThievingFailureXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.ThievingAttemptFail, 0f, DefaultThievingXpPerFailure);

        private float GetTakedownSuccessXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.TakedownAttemptSuccess, 0f, DefaultTakedownXpPerSuccess);

        private float GetTakedownFailureXpRate() => ResolveXpActivityRate(
            AttributeXpRateKey.TakedownAttemptFail, 0f, DefaultTakedownXpPerFailure);

        // ── XP debug & validation ────────────────────────────────────────────────────────────

        /// <summary>Logs XP changes if debug conditions are met.</summary>
        private void LogXpDebug(UnitStatKey key, string message)
        {
            if (!ShouldLogXpDebug(key)) return;

            var unit = GetComponent<Unit>();
            var unitName = unit != null ? unit.gameObject.name : gameObject.name;
            var role = unit != null ? unit.Role.ToString() : "UnknownRole";
            Debug.Log($"[XP DEBUG][UnitStats][{unitName}][{role}][{key}] {message}", this);
        }

        /// <summary>
        ///     Validates if XP logging should occur based on the global debug toggle, the
        ///     combat-only filter, and the player-only filter.
        /// </summary>
        private bool ShouldLogXpDebug(UnitStatKey key)
        {
            if (!enableLiveXpDebug) return false;

            if (liveXpDebugCombatSkillsOnly && !IsCombatStat(key)) return false;

            if (!logOnlyPlayerXp) return true;

            var unit = GetComponent<Unit>();
            return unit != null && unit.Role == UnitRole.Player;
        }

        private float GetXpRequiredForLevel(UnitStatKey key, int level)
        {
            var clampedLevel = Mathf.Clamp(level, MinSkillLevel, MaxSkillLevel);

            if (clampedLevel >= MaxSkillLevel) return 0f;

            var (baseReq, growthPerLevel) = GetProgressionConstants(key);
            return EvaluateXpRequirement(key, clampedLevel, baseReq, growthPerLevel);
        }

        private float EvaluateXpRequirement(UnitStatKey key, int level, float baseReq, float growthPerLevel)
        {
            var clampedLevel = Mathf.Clamp(level, MinSkillLevel, MaxSkillLevel);
            if (clampedLevel >= MaxSkillLevel) return 0f;

            // P2 / PLAN §3 decision 1: Shooting, Melee and Strength share the approved front-loaded
            // curve. Strength is deliberately on the same curve (§4: "same curve as Melee/Shooting").
            // Driving joins them per the Driving design: its levels use the same front-loaded curve.
            // A table row opts in with sharedXpCurve: true, so combat specialities use it too.
            if (UsesSharedXpCurve(key)) return SkillXpCost.XpToNext(clampedLevel);

            if (attributeConfiguration != null)
                return attributeConfiguration.EvaluateXpRequirement(
                    key,
                    clampedLevel,
                    MinSkillLevel,
                    MaxSkillLevel,
                    baseReq,
                    growthPerLevel);

            return Mathf.Max(0f, baseReq + (clampedLevel - MinSkillLevel) * growthPerLevel);
        }

        private static bool UsesSharedXpCurve(UnitStatKey key)
        {
            if (key is UnitStatKey.Shooting or UnitStatKey.Melee or UnitStatKey.Strength or UnitStatKey.Driving)
                return true;

            return UnitStatCatalog.TryGetDefinition(key, out var definition) && definition.UsesSharedXpCurve;
        }

        /// <summary>
        ///     Clamps every trainable stat into range.
        /// </summary>
        /// <remarks>
        ///     Iterates <see cref="UnitStatCatalog.TrainableStatKeys" /> rather than
        ///     <c>for (var i = 0; i &lt;= (int)UnitSkillType.Stealth; i++)</c>. The old bound was the
        ///     last enum member, so any stat appended after Stealth was silently never clamped — and
        ///     this runs from both <c>Awake</c> and <c>OnValidate</c>.
        /// </remarks>
        private void ClampSkillsToBounds()
        {
            var keys = UnitStatCatalog.NamedTrainableStatKeys;
            for (var i = 0; i < keys.Length; i++)
            {
                ref var val = ref GetLevelRef(keys[i]);
                val = Mathf.Clamp(val, MinSkillLevel, MaxSkillLevel);
            }

            if (_extendedLevels == null) return;

            for (var i = 0; i < _extendedLevels.Length; i++)
                _extendedLevels[i] = Mathf.Clamp(_extendedLevels[i], MinSkillLevel, MaxSkillLevel);
        }

        private void AutoResolveReferences()
        {
            if (unitHealth == null) unitHealth = GetComponent<UnitHealth>();
        }
    }
}
