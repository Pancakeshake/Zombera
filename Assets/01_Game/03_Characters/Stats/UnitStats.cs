#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.Characters
{
    public enum PostureState
    {
        Upright,
        Crouching,
        Crawling
    }

    /// <summary>
    ///     Stores gameplay attributes used by combat, crafting, and AI behavior decisions.
    /// </summary>
    public sealed partial class UnitStats : MonoBehaviour
    {
        public const int MinSkillLevel = 1;
        public const int MaxSkillLevel = 100;
        /// <summary>
        ///     Shared progression fallback for stats whose curve is authored in
        ///     <see cref="AttributeConfiguration" /> rather than in a serialized pair on this component.
        /// </summary>
        private const float DefaultXpBaseRequirement = 20f;

        private const float DefaultXpRequirementGrowthPerLevel = 4f;

        private const float DefaultStrengthXpPerMeterHeavyCarry = 0.2f;
        private const float DefaultStrengthXpPerWeightedCombatHit = 2.5f;
        private const float DefaultStrengthXpPerWeightTrainingRep = 8f;
        private const float DefaultMeleeXpPerHit = 3f;
        private const float DefaultShootingXpPerRangedHit = 3f;
        private const float DefaultAgilityXpPerMeterSprinted = 0.1f;
        private const float DefaultEnduranceXpPerSecondExertion = 0.05f;
        private const float DefaultMedicalXpPerHealPoint = 0.08f;
        private const float DefaultEngineeringXpPerPiecePlaced = 12f;
        private const float DefaultScavengingXpPerContainer = 8f;
        private const float DefaultStealthXpPerSecondUndetected = 0.04f;
        private const float DefaultConstitutionXpPerDamagePoint = 0.02f;
        private const float DefaultConstitutionXpPerMeal = 10f;
        private const float DefaultConstitutionXpPerVitamin = 5f;

        // Appended stats. These have no serialized override field on purpose — see
        // UnitStats.Utility.ResolveFallbackProgressionConstants for why.

        private const float DefaultPerceptionXpPerSecondSpotting = 0.04f;
        private const float DefaultCraftingXpPerItemCompleted = 10f;
        private const float DefaultCookingXpPerMealPrepared = 10f;
        private const float DefaultVigilanceXpPerSecondWatch = 0.04f;
        private const float DefaultNegotiationXpPerDeal = 12f;
        private const float DefaultMechanicsXpPerRepairPoint = 0.08f;
        private const float DefaultLeadershipXpPerOrder = 4f;

        // Perception / stealth feature. A failed attempt is worth less than a successful one.
        private const float DefaultThievingXpPerSuccess = 1f;
        private const float DefaultThievingXpPerFailure = 0.25f;
        private const float DefaultTakedownXpPerSuccess = 2f;
        private const float DefaultTakedownXpPerFailure = 0.5f;

        // ── Tier 1 — attributes. Trained by living, never assigned to a job. ────────────────
        // Field names are persisted in prefabs, scenes and PlayerSaveData; do not rename
        // without a matching [FormerlySerializedAs] on the save DTO.

        [Header("Attributes (Tier 1 — trained by living)")] [SerializeField]
        private int strength = MinSkillLevel;

        [SerializeField] private int agility = MinSkillLevel;
        [SerializeField] private int constitution = MinSkillLevel;
        [SerializeField] private int endurance = MinSkillLevel;
        [SerializeField] private int perception = MinSkillLevel;

        // ── Tier 2 — skills. Trained by being assigned to the matching job. ─────────────────

        [Header("Skills (Tier 2 — trained by doing the job)")] [SerializeField]
        private int shooting = MinSkillLevel;

        [SerializeField] private int melee = MinSkillLevel;
        [SerializeField] private int medical = MinSkillLevel;
        [SerializeField] private int engineering = MinSkillLevel;
        [SerializeField] private int scavenging = MinSkillLevel;
        [SerializeField] private int stealth = MinSkillLevel;
        [SerializeField] private int crafting = MinSkillLevel;
        [SerializeField] private int cooking = MinSkillLevel;
        [SerializeField] private int vigilance = MinSkillLevel;
        [SerializeField] private int negotiation = MinSkillLevel;
        [SerializeField] private int mechanics = MinSkillLevel;
        [SerializeField] private int leadership = MinSkillLevel;
        [SerializeField] private int thieving = MinSkillLevel;
        [SerializeField] private int takedown = MinSkillLevel;
        [SerializeField] private int driving = MinSkillLevel;
        [SerializeField] private int electrician = MinSkillLevel;
        [SerializeField] private int smithing = MinSkillLevel;

        [Header("Survival")] [SerializeField] private float stamina = 100f;

        [SerializeField] [Min(1f)] private float baseMaxStamina = 100f;
        [SerializeField] [Min(0f)] private float staminaDrainPerSecondSprint = 15f;
        [SerializeField] [Min(0f)] private float staminaRegenPerSecondIdle = 8f;
        [SerializeField] [Min(0f)] private float staminaRegenPerSecondWalk = 4f;
        [SerializeField] [Min(0f)] private float staminaRegenDelaySeconds = 1.5f;
        [SerializeField] private UnitHealth unitHealth;

        [Header("Data-Driven Tuning")]
        [SerializeField] private AttributeConfiguration attributeConfiguration;

        [Header("Strength Progression")] [SerializeField] [Min(1f)]
        private float strengthXpBaseRequirement = 20f;

        [SerializeField] [Min(0f)] private float strengthXpRequirementGrowthPerLevel = 4f;
        [SerializeField] [Range(1f, 2f)] private float strengthDamageMultiplierAtLevel100 = 2f;
        [SerializeField] [Min(0f)] private float strengthHealthBonusPerLevelPercent = 0.2f;

        [Header("Strength Activities")] [SerializeField] [Range(0f, 1f)]
        private float heavyCarryThreshold01 = 0.7f;

        [SerializeField] [Range(0f, 0.5f)] private float encumbranceSpeedPenaltyMax = 0.35f;
        [SerializeField] [Min(0f)] private float strengthXpPerMeterHeavyCarry = 0.2f;
        [SerializeField] [Min(0f)] private float strengthXpPerWeightedCombatHit = 2.5f;
        [SerializeField] [Min(1f)] private float weightedUnarmedXpMultiplier = 1.15f;
        [SerializeField] [Min(0f)] private float strengthXpPerWeightTrainingRep = 8f;

        // ── Toughness is DERIVED, not leveled ────────────────────────────────────────────────
        // It has no progression curve and no XP rate, because it is computed from Constitution at
        // read time. Only its effect ceiling is tunable here.

        [Header("Toughness (derived from Constitution)")] [SerializeField] [Range(0f, 0.5f)]
        private float toughnessDamageReductionAtLevel100 = 0.5f;

        [Header("Constitution Progression")] [SerializeField] [Min(1f)]
        private float constitutionXpBaseRequirement = 30f;

        [SerializeField] [Min(0f)] private float constitutionXpRequirementGrowthPerLevel = 6f;
        [SerializeField] [Min(0f)] private float constitutionHealthBonusPerLevelPercent = 0.5f;
        [SerializeField] [Min(0f)] private float constitutionXpPerMeal = 10f;
        [SerializeField] [Min(0f)] private float constitutionXpPerVitamin = 5f;
        [SerializeField] [Min(0f)] private float constitutionXpPerDamagePoint = 0.02f;

        [Header("Shooting Progression")] [SerializeField] [Min(1f)]
        private float shootingXpBaseRequirement = 20f;

        [SerializeField] [Min(0f)] private float shootingXpRequirementGrowthPerLevel = 4f;
        [SerializeField] [Range(1f, 2f)] private float shootingDamageMultiplierAtLevel100 = 1.5f;
        [SerializeField] [Range(0f, 1f)] private float shootingRangeBonusAtLevel100 = 0.5f;
        [SerializeField] [Range(0f, 0.4f)] private float shootingHitChanceBonusAtLevel100 = 0.3f;
        [SerializeField] [Min(0f)] private float shootingXpPerRangedHit = 3f;

        [Header("Melee Progression")] [SerializeField] [Min(1f)]
        private float meleeXpBaseRequirement = 20f;

        [SerializeField] [Min(0f)] private float meleeXpRequirementGrowthPerLevel = 4f;
        [SerializeField] [Range(1f, 2f)] private float meleeDamageMultiplierAtLevel100 = 1.75f;
        [SerializeField] [Min(0f)] private float meleeXpPerHit = 3f;
        [SerializeField] [Range(0f, 0.5f)] private float meleeAttackSpeedBonusAtLevel100 = 0.4f;
        [SerializeField] [Range(0f, 0.5f)] private float meleeKnockbackChanceAtLevel100 = 0.3f;

        [Header("Agility Progression")] [SerializeField] [Min(1f)]
        private float agilityXpBaseRequirement = 22f;

        [SerializeField] [Min(0f)] private float agilityXpRequirementGrowthPerLevel = 4f;
        [SerializeField] [Range(0f, 0.5f)] private float agilityMoveSpeedBonusAtLevel100 = 0.4f;
        [SerializeField] [Range(0f, 0.35f)] private float agilityDodgeBonusAtLevel100 = 0.25f;
        [SerializeField] [Min(0f)] private float agilityXpPerMeterSprinted = 0.1f;

        [Header("Endurance Progression")] [SerializeField] [Min(1f)]
        private float enduranceXpBaseRequirement = 22f;

        [SerializeField] [Min(0f)] private float enduranceXpRequirementGrowthPerLevel = 4f;
        [SerializeField] [Range(0f, 1f)] private float enduranceStaminaBonusAtLevel100 = 1f;
        [SerializeField] [Range(0f, 1f)] private float enduranceRegenBonusAtLevel100 = 0.75f;
        [SerializeField] [Min(0f)] private float enduranceXpPerSecondExertion = 0.05f;

        [Header("Medical Progression")] [SerializeField] [Min(1f)]
        private float medicalXpBaseRequirement = 25f;

        [SerializeField] [Min(0f)] private float medicalXpRequirementGrowthPerLevel = 5f;
        [SerializeField] [Range(0f, 1f)] private float medicalHealBonusAtLevel100 = 0.5f;
        [SerializeField] [Min(0f)] private float medicalXpPerHealPoint = 0.08f;

        [Header("Engineering Progression")] [SerializeField] [Min(1f)]
        private float engineeringXpBaseRequirement = 25f;

        [SerializeField] [Min(0f)] private float engineeringXpRequirementGrowthPerLevel = 5f;
        [SerializeField] [Min(0f)] private float engineeringXpPerPiecePlaced = 12f;
        [SerializeField] [Range(0f, 0.5f)] private float engineeringBuildSpeedBonusAtLevel100 = 0.4f;
        [SerializeField] [Range(0f, 0.35f)] private float strengthKnockbackChanceBonusAtLevel100 = 0.25f;

        [Header("Scavenging Progression")] [SerializeField] [Min(1f)]
        private float scavengingXpBaseRequirement = 18f;

        [SerializeField] [Min(0f)] private float scavengingXpRequirementGrowthPerLevel = 3f;
        [SerializeField] [Range(0f, 1f)] private float scavengingLootBonusAtLevel100 = 0.5f;
        [SerializeField] [Min(0f)] private float scavengingXpPerContainer = 8f;

        [Header("Stealth Progression")] [SerializeField] [Min(1f)]
        private float stealthXpBaseRequirement = 20f;

        [SerializeField] [Min(0f)] private float stealthXpRequirementGrowthPerLevel = 4f;
        [SerializeField] [Range(0f, 0.75f)] private float stealthDetectionRadiusReductionAtLevel100 = 0.6f;
        [SerializeField] [Min(0f)] private float stealthXpPerSecondUndetected = 0.04f;

        // ── Appended stat effects ────────────────────────────────────────────────────────────
        // Effect ceilings for the stats added in the attribute/skill split. Each is read by a
        // matching accessor in UnitStats.Effects. Several of those accessors are declared ahead of
        // the system that will consume them — see docs/attributes.md for which are live.

        [Header("Perception Effects")] [SerializeField] [Range(0f, 1f)]
        private float perceptionDetectionBonusAtLevel100 = 0.75f;

        [SerializeField] [Range(0f, 0.4f)] private float perceptionAimBonusAtLevel100 = 0.25f;

        [Header("Crafting Effects")] [SerializeField] [Range(0f, 1f)]
        private float craftingSpeedBonusAtLevel100 = 0.6f;

        [SerializeField] [Range(0f, 0.5f)] private float craftingQualityBonusAtLevel100 = 0.35f;

        [Header("Cooking Effects")] [SerializeField] [Range(0f, 1f)]
        private float cookingNutritionBonusAtLevel100 = 0.5f;

        [SerializeField] [Range(0f, 1f)] private float cookingPoisonResistAtLevel100 = 0.8f;

        [Header("Vigilance Effects")] [SerializeField] [Range(0f, 1f)]
        private float vigilanceSpotRangeBonusAtLevel100 = 0.7f;

        [SerializeField] [Range(0f, 1f)] private float vigilanceReactionBonusAtLevel100 = 0.5f;

        [Header("Negotiation Effects")] [SerializeField] [Range(0f, 1f)]
        private float negotiationStandingGainBonusAtLevel100 = 0.75f;

        [SerializeField] [Range(0f, 0.5f)] private float negotiationPriceBonusAtLevel100 = 0.3f;

        [Header("Mechanics Effects")] [SerializeField] [Range(0f, 1f)]
        private float mechanicsRepairSpeedBonusAtLevel100 = 0.75f;

        [SerializeField] [Range(0f, 0.5f)] private float mechanicsRepairCostReductionAtLevel100 = 0.4f;

        [Header("Leadership Effects")] [Min(0f)]
        private float leadershipSquadSizeBonusAtLevel100 = 4f;

        [SerializeField] [Range(0f, 1f)] private float leadershipAuraRadiusBonusAtLevel100 = 0.5f;
        [Header("Posture")] [SerializeField] [Range(0f, 2f)]
        private float crouchSpeedAtLevel1 = 0.275f;

        [SerializeField] [Range(0f, 2f)] private float crouchSpeedAtLevel100 = 1.1f;
        [SerializeField] [Range(0f, 2f)] private float crawlSpeedAtLevel1 = 0.14f;
        [SerializeField] [Range(0f, 2f)] private float crawlSpeedAtLevel100 = 0.56f;
        [SerializeField] [Range(0f, 1f)] private float crouchDetectionMultiplier = 0.65f;
        [SerializeField] [Range(0f, 1f)] private float crawlDetectionMultiplier = 0.35f;
        [SerializeField] [Min(1f)] private float crouchStealthXpMultiplier = 2f;
        [SerializeField] [Min(1f)] private float crawlStealthXpMultiplier = 4f;

        [Header("Runtime — Attribute XP")] [SerializeField] [Min(0f)]
        private float strengthExperience;

        [SerializeField] [Min(0f)] private float agilityExperience;
        [SerializeField] [Min(0f)] private float constitutionExperience;
        [SerializeField] [Min(0f)] private float enduranceExperience;
        [SerializeField] [Min(0f)] private float perceptionExperience;

        [Header("Runtime — Skill XP")] [SerializeField] [Min(0f)]
        private float shootingExperience;

        [SerializeField] [Min(0f)] private float meleeExperience;
        [SerializeField] [Min(0f)] private float medicalExperience;
        [SerializeField] [Min(0f)] private float engineeringExperience;
        [SerializeField] [Min(0f)] private float scavengingExperience;
        [SerializeField] [Min(0f)] private float stealthExperience;
        [SerializeField] [Min(0f)] private float craftingExperience;
        [SerializeField] [Min(0f)] private float cookingExperience;
        [SerializeField] [Min(0f)] private float vigilanceExperience;
        [SerializeField] [Min(0f)] private float negotiationExperience;
        [SerializeField] [Min(0f)] private float mechanicsExperience;
        [SerializeField] [Min(0f)] private float leadershipExperience;
        [SerializeField] [Min(0f)] private float thievingExperience;
        [SerializeField] [Min(0f)] private float takedownExperience;
        [SerializeField] [Min(0f)] private float drivingExperience;
        [SerializeField] [Min(0f)] private float electricianExperience;
        [SerializeField] [Min(0f)] private float smithingExperience;

        [Header("Debug")] [SerializeField] private bool enableLiveXpDebug;

        [SerializeField] private bool logOnlyPlayerXp = true;
        [SerializeField] private bool liveXpDebugCombatSkillsOnly = true;

        // Flat bonuses applied by equipped items. Reflected in GetStatValue() only.
        // Keyed by the append-only UnitStatKey so armour and item assets can name any stat,
        // including the appended ones, without a tier enum in the persistence path.
        private readonly Dictionary<UnitStatKey, int> _equipmentBonuses = new();
        private bool _hasStrengthBaseHealth;

        // Posture state

        private float _strengthBaseMaxHealth = 100f;

        // Raw stat levels, WITHOUT equipment bonuses. Hot paths (combat math) read these directly;
        // GetStatValue is the bonus-aware read. Prefer these over GetStatLevel when you already know
        // the concrete stat, since they compile to a field load.
        //
        // Toughness is deliberately absent: it is derived from Constitution at read time, not stored.
        // See UnitStats.Effects.GetToughnessDamageReduction.
        public int Strength => strength;
        public int Agility => agility;
        public int Constitution => constitution;
        public int Endurance => endurance;
        public int Perception => perception;

        public int Shooting => shooting;
        public int Melee => melee;
        public int Medical => medical;
        public int Engineering => engineering;
        public int Scavenging => scavenging;
        public int Stealth => stealth;
        public int Crafting => crafting;
        public int Cooking => cooking;
        public int Vigilance => vigilance;
        public int Negotiation => negotiation;
        public int Mechanics => mechanics;
        public int Leadership => leadership;
        public int Thieving => thieving;
        public int Takedown => takedown;
        public int Driving => driving;
        public int Electrician => electrician;
        public int Smithing => smithing;
        public float Stamina => stamina;
        public float MaxStamina => baseMaxStamina * GetEnduranceStaminaMultiplier();
        public float StaminaRatio => MaxStamina > 0f ? Mathf.Clamp01(stamina / MaxStamina) : 0f;
        public float StaminaDrainPerSecondSprint => staminaDrainPerSecondSprint;
        public float StaminaRegenPerSecondIdle => staminaRegenPerSecondIdle * GetEnduranceRegenMultiplier();
        public float StaminaRegenPerSecondWalk => staminaRegenPerSecondWalk * GetEnduranceRegenMultiplier();
        public float StaminaRegenDelaySeconds => staminaRegenDelaySeconds;

        public PostureState CurrentPosture { get; private set; } = PostureState.Upright;

        /// <summary>Fires with (currentStamina, maxStamina) whenever stamina changes.</summary>
        public event Action<float, float> StaminaChanged;

        private void Awake()
        {
            AutoResolveReferences();
            ClampSkillsToBounds();
            CacheStrengthBaseHealthIfNeeded();
            ApplyAllHealthBonuses(false);
        }

    #if UNITY_EDITOR
        private void OnValidate()
        {
            AutoResolveReferences();
            ClampSkillsToBounds();
            strengthExperience = Mathf.Max(0f, strengthExperience);
            strengthDamageMultiplierAtLevel100 = Mathf.Clamp(strengthDamageMultiplierAtLevel100, 1f, 2f);
            weightedUnarmedXpMultiplier = Mathf.Max(1f, weightedUnarmedXpMultiplier);
        }
    #endif
    }
}