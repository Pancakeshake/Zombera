#region

using System;
using UnityEngine;
using UnityEngine.Serialization;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     XP activity rate keys. One per trainable trigger; see <c>UnitStats.Activities</c>.
    /// </summary>
    /// <remarks>
    ///     Appended, never reordered — these are persisted as integers in
    ///     <see cref="AttributeConfiguration" /> assets, and <c>GetXpRate</c> silently falls back to
    ///     the caller's default when a key is absent, so a shift would mis-tune rather than error.
    /// </remarks>
    public enum AttributeXpRateKey
    {
        StrengthWeightTrainingRep,
        StrengthHeavyCarryPerMeter,
        StrengthWeightedCombatHit,
        ConstitutionDamagePerPoint,
        ConstitutionMeal,
        ConstitutionVitamin,
        ShootingHit,
        MeleeHit,
        AgilitySprintPerMeter,
        EnduranceExertionPerSecond,
        MedicalHealPerPoint,
        EngineeringPiecePlaced,
        ScavengingContainer,
        StealthUndetectedPerSecond,

        // Appended with the attribute/skill split.
        PerceptionSpottingPerSecond,
        CraftingItemCompleted,
        CookingMealPrepared,
        VigilanceWatchPerSecond,
        NegotiationDealClosed,
        MechanicsRepairPerPoint,
        LeadershipOrderIssued,

        // Appended with the perception / stealth feature. One key per outcome, because a failed
        // attempt trains the skill less than a successful one.
        ThievingAttemptSuccess,
        ThievingAttemptFail,
        TakedownAttemptSuccess,
        TakedownAttemptFail
    }

    [CreateAssetMenu(menuName = "Zombera/Characters/Attribute Configuration", fileName = "AttributeConfiguration")]
    public sealed class AttributeConfiguration : ScriptableObject
    {
        [Serializable]
        public struct SkillProgressionTuning
        {
            /// <summary>
            ///     Which stat this row tunes.
            /// </summary>
            /// <remarks>
            ///     Typed as <see cref="UnitStatKey" />, the append-only persistence key — NOT as
            ///     <c>UnitSkillType</c>. That matters: this field is serialized as an integer, so
            ///     keying it by a tier enum would silently re-point every authored row the moment the
            ///     tier is re-cut. The field was named <c>skillType</c>; the former name is preserved
            ///     so existing assets keep their values.
            /// </remarks>
            [FormerlySerializedAs("skillType")]
            public UnitStatKey statKey;

            [Min(1f)] public float baseXpRequirement;
            [Min(0f)] public float growthPerLevel;

            [Tooltip("Optional multiplier curve applied across skill progression (X = normalized level, Y = multiplier).")]
            public AnimationCurve growthMultiplierCurve;
        }

        [Serializable]
        public struct ActivityRateTuning
        {
            public AttributeXpRateKey key;
            [Min(0f)] public float rate;
        }

        [Header("Progression")]
        [Tooltip("Curve per stat. A stat with no row here falls back to its serialized per-field default, silently — " +
                 "UnitStatCatalog.TrainableStatKeys is the authoritative list of stats that need a row.")]
        [SerializeField]
        private SkillProgressionTuning[] skillProgression =
        {
            // Attributes (tier 1)
            new() { statKey = UnitStatKey.Strength, baseXpRequirement = 20f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Agility, baseXpRequirement = 22f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Constitution, baseXpRequirement = 30f, growthPerLevel = 6f },
            new() { statKey = UnitStatKey.Endurance, baseXpRequirement = 22f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Perception, baseXpRequirement = 22f, growthPerLevel = 4f },

            // Skills (tier 2)
            new() { statKey = UnitStatKey.Shooting, baseXpRequirement = 20f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Melee, baseXpRequirement = 20f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Medical, baseXpRequirement = 25f, growthPerLevel = 5f },
            new() { statKey = UnitStatKey.Engineering, baseXpRequirement = 25f, growthPerLevel = 5f },
            new() { statKey = UnitStatKey.Scavenging, baseXpRequirement = 18f, growthPerLevel = 3f },
            new() { statKey = UnitStatKey.Stealth, baseXpRequirement = 20f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Crafting, baseXpRequirement = 25f, growthPerLevel = 5f },
            new() { statKey = UnitStatKey.Cooking, baseXpRequirement = 20f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Vigilance, baseXpRequirement = 22f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Negotiation, baseXpRequirement = 24f, growthPerLevel = 5f },
            new() { statKey = UnitStatKey.Mechanics, baseXpRequirement = 26f, growthPerLevel = 5f },
            new() { statKey = UnitStatKey.Leadership, baseXpRequirement = 30f, growthPerLevel = 6f },

            // Perception / stealth feature. Same 20 + 4/level curve as Stealth.
            new() { statKey = UnitStatKey.Thieving, baseXpRequirement = 20f, growthPerLevel = 4f },
            new() { statKey = UnitStatKey.Takedown, baseXpRequirement = 20f, growthPerLevel = 4f },

            // Driving. The shared front-loaded curve is used at runtime (see EvaluateXpRequirement);
            // the row remains for the data-driven layer and for any future retune.
            new() { statKey = UnitStatKey.Driving, baseXpRequirement = 20f, growthPerLevel = 4f },

            // Electrician and Smithing match Mechanics' cost.
            new() { statKey = UnitStatKey.Electrician, baseXpRequirement = 26f, growthPerLevel = 5f },
            new() { statKey = UnitStatKey.Smithing, baseXpRequirement = 26f, growthPerLevel = 5f }

            // UnitStatKey.Toughness is intentionally absent: it is a reserved slot with no progression.
        };

        [Header("XP Activity Rates")]
        [SerializeField]
        private ActivityRateTuning[] activityRates =
        {
            new() { key = AttributeXpRateKey.StrengthWeightTrainingRep, rate = 8f },
            new() { key = AttributeXpRateKey.StrengthHeavyCarryPerMeter, rate = 0.2f },
            new() { key = AttributeXpRateKey.StrengthWeightedCombatHit, rate = 2.5f },
            new() { key = AttributeXpRateKey.ConstitutionDamagePerPoint, rate = 0.02f },
            new() { key = AttributeXpRateKey.ConstitutionMeal, rate = 10f },
            new() { key = AttributeXpRateKey.ConstitutionVitamin, rate = 5f },
            new() { key = AttributeXpRateKey.ShootingHit, rate = 3f },
            new() { key = AttributeXpRateKey.MeleeHit, rate = 3f },
            new() { key = AttributeXpRateKey.AgilitySprintPerMeter, rate = 0.1f },
            new() { key = AttributeXpRateKey.EnduranceExertionPerSecond, rate = 0.05f },
            new() { key = AttributeXpRateKey.MedicalHealPerPoint, rate = 0.08f },
            new() { key = AttributeXpRateKey.EngineeringPiecePlaced, rate = 12f },
            new() { key = AttributeXpRateKey.ScavengingContainer, rate = 8f },
            new() { key = AttributeXpRateKey.StealthUndetectedPerSecond, rate = 0.04f },
            new() { key = AttributeXpRateKey.PerceptionSpottingPerSecond, rate = 0.04f },
            new() { key = AttributeXpRateKey.CraftingItemCompleted, rate = 10f },
            new() { key = AttributeXpRateKey.CookingMealPrepared, rate = 10f },
            new() { key = AttributeXpRateKey.VigilanceWatchPerSecond, rate = 0.04f },
            new() { key = AttributeXpRateKey.NegotiationDealClosed, rate = 12f },
            new() { key = AttributeXpRateKey.MechanicsRepairPerPoint, rate = 0.08f },
            new() { key = AttributeXpRateKey.LeadershipOrderIssued, rate = 4f },
            new() { key = AttributeXpRateKey.ThievingAttemptSuccess, rate = 1f },
            new() { key = AttributeXpRateKey.ThievingAttemptFail, rate = 0.25f },
            new() { key = AttributeXpRateKey.TakedownAttemptSuccess, rate = 2f },
            new() { key = AttributeXpRateKey.TakedownAttemptFail, rate = 0.5f }
        };

        public bool TryGetProgression(UnitStatKey key, out SkillProgressionTuning tuning)
        {
            if (skillProgression != null)
            {
                for (var i = 0; i < skillProgression.Length; i++)
                {
                    if (skillProgression[i].statKey != key) continue;
                    tuning = skillProgression[i];
                    return true;
                }
            }

            tuning = default;
            return false;
        }

        public float EvaluateXpRequirement(
            UnitStatKey key,
            int level,
            int minLevel,
            int maxLevel,
            float fallbackBaseRequirement,
            float fallbackGrowthPerLevel)
        {
            var clampedLevel = Mathf.Clamp(level, minLevel, maxLevel);
            if (clampedLevel >= maxLevel) return 0f;

            var baseReq = Mathf.Max(1f, fallbackBaseRequirement);
            var growth = Mathf.Max(0f, fallbackGrowthPerLevel);
            AnimationCurve curve = null;

            if (TryGetProgression(key, out var tuning))
            {
                if (tuning.baseXpRequirement > 0f) baseReq = tuning.baseXpRequirement;
                growth = Mathf.Max(0f, tuning.growthPerLevel);
                curve = tuning.growthMultiplierCurve;
            }

            var baseRequiredXp = baseReq + (clampedLevel - minLevel) * growth;
            if (curve == null || curve.length == 0) return Mathf.Max(0f, baseRequiredXp);

            var normalizedLevel = maxLevel > minLevel
                ? (clampedLevel - minLevel) / (float)(maxLevel - minLevel)
                : 0f;
            var multiplier = Mathf.Max(0f, curve.Evaluate(Mathf.Clamp01(normalizedLevel)));
            return Mathf.Max(0f, baseRequiredXp * multiplier);
        }

        public float GetXpRate(AttributeXpRateKey key, float fallbackRate)
        {
            var fallback = Mathf.Max(0f, fallbackRate);
            if (activityRates == null) return fallback;

            for (var i = 0; i < activityRates.Length; i++)
            {
                if (activityRates[i].key != key) continue;
                return Mathf.Max(0f, activityRates[i].rate);
            }

            return fallback;
        }
    }
}
