using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        // ── Tier 2 — skills ──────────────────────────────────────────────────────────────────

        public int GetSkillLevel(UnitSkillType skillType)
        {
            return ReadLevel(skillType.ToStatKey());
        }

        public float GetCurrentExperience(UnitSkillType skillType)
        {
            return ReadExperience(skillType.ToStatKey());
        }

        public float GetExperienceRequiredForNextLevel(UnitSkillType skillType)
        {
            var key = skillType.ToStatKey();
            return GetXpRequiredForLevel(key, ReadLevel(key));
        }

        /// <summary>
        ///     Skill level including flat equipment bonuses.
        /// </summary>
        /// <remarks>
        ///     Currently has exactly one gameplay caller (<c>PlayerInputController.Bow</c>). Every
        ///     other reader uses the raw per-stat property or <see cref="GetSkillLevel" />, which is
        ///     why the <c>ArmorStatBonus</c> data in the project's armour assets is largely inert.
        ///     Left in place deliberately: the fix is to wire consumers, not to delete the accessor.
        /// </remarks>
        public int GetSkillValue(UnitSkillType skillType)
        {
            return GetStatValue(skillType.ToStatKey());
        }

        /// <summary>Any stat's level including flat equipment bonuses.</summary>
        public int GetStatValue(UnitStatKey key)
        {
            var bonus = _equipmentBonuses.GetValueOrDefault(key);
            return Mathf.Clamp(ReadLevel(key) + bonus, MinSkillLevel, MaxSkillLevel);
        }

        public void AddEquipmentBonus(UnitStatKey stat, int flat)
        {
            if (flat == 0) return;

            // A bonus on a stat that holds no level can never be applied, and would throw the moment
            // anything read it back through GetStatValue. Two chest armour assets authored before the
            // tier split pointed at the reserved UnitStatKey.Toughness slot in exactly this way and
            // silently granted nothing. Reject at the door rather than storing a landmine.
            if (!UnitStatCatalog.IsTrainable(stat))
            {
                Debug.LogWarning(
                    $"[UnitStats] Ignoring equipment bonus +{flat} for '{stat}': that stat holds no level " +
                    "(reserved or derived slot). Re-author the item against a trainable stat.",
                    this);
                return;
            }

            _equipmentBonuses.TryGetValue(stat, out var current);
            _equipmentBonuses[stat] = current + flat;
        }

        public void RemoveEquipmentBonus(UnitStatKey stat, int flat)
        {
            if (flat == 0 || !_equipmentBonuses.TryGetValue(stat, out var current)) return;
            var newVal = current - flat;
            if (newVal == 0)
                _equipmentBonuses.Remove(stat);
            else
                _equipmentBonuses[stat] = newVal;
        }

        // ── Tier 1 — attributes ──────────────────────────────────────────────────────────────

        public float GetAttributeExperience(UnitAttributeType attribute)
        {
            return GetExperienceRef(attribute.ToStatKey());
        }

        public float GetAttributeExperienceRequiredForNextLevel(UnitAttributeType attribute)
        {
            var key = attribute.ToStatKey();
            return GetXpRequiredForLevel(key, GetLevelRef(key));
        }

        /// <summary>XP still needed to reach the next level of any stat.</summary>
        public float GetStatExperienceRequiredForNextLevel(UnitStatKey key)
        {
            if (!UnitStatCatalog.IsTrainable(key)) return 0f;
            return GetXpRequiredForLevel(key, ReadLevel(key));
        }

        // ── Generic write path ───────────────────────────────────────────────────────────────

        public void SetStat(UnitStatKey key, int value)
        {
            var clampedValue = Mathf.Clamp(value, MinSkillLevel, MaxSkillLevel);
            if (CanSkipExtendedWrite(key, clampedValue, 0f)) return;

            ref var level = ref GetLevelRef(key);

            if (level == clampedValue) return;

            level = clampedValue;
            RecomputeHealthIfScaling(key);
        }

        public void SetStatProgress(UnitStatKey key, int level, float currentExperience)
        {
            var clampedLevel = Mathf.Clamp(level, MinSkillLevel, MaxSkillLevel);
            var clampedXp = Mathf.Max(0f, currentExperience);

            if (clampedLevel >= MaxSkillLevel)
            {
                clampedXp = 0f;
            }
            else
            {
                var maxXpForLevel = GetXpRequiredForLevel(key, clampedLevel);
                clampedXp = maxXpForLevel > 0f ? Mathf.Clamp(clampedXp, 0f, maxXpForLevel - 0.0001f) : 0f;
            }

            if (CanSkipExtendedWrite(key, clampedLevel, clampedXp)) return;

            ref var currentLevel = ref GetLevelRef(key);
            ref var currentXpField = ref GetExperienceRef(key);

            var changed = currentLevel != clampedLevel;
            currentLevel = clampedLevel;
            currentXpField = clampedXp;

            if (changed) RecomputeHealthIfScaling(key);
        }

        private bool CanSkipExtendedWrite(UnitStatKey key, int level, float experience)
        {
            return !HasExtendedStore
                   && level == MinSkillLevel
                   && experience <= 0f
                   && UnitStatCatalog.IsExtended(key);
        }

        public void SetSkill(UnitSkillType skillType, int value)
        {
            SetStat(skillType.ToStatKey(), value);
        }

        public void SetSkillProgress(UnitSkillType skillType, int level, float currentExperience)
        {
            SetStatProgress(skillType.ToStatKey(), level, currentExperience);
        }

        public void SetAttribute(UnitAttributeType attribute, int value)
        {
            SetStat(attribute.ToStatKey(), value);
        }

        public void SetAttributeProgress(UnitAttributeType attribute, int level, float currentExperience)
        {
            SetStatProgress(attribute.ToStatKey(), level, currentExperience);
        }

        /// <summary>
        ///     Resets every trainable stat to its floor.
        /// </summary>
        /// <remarks>
        ///     Iterates the catalog rather than using the last enum member as a bound — the previous
        ///     <c>for (var i = 0; i &lt;= (int)UnitSkillType.Stealth; i++)</c> silently stopped covering
        ///     the enum once anything was appended after Stealth.
        /// </remarks>
        public void ResetAllSkillsToLevelOne()
        {
            var keys = UnitStatCatalog.NamedTrainableStatKeys;
            for (var i = 0; i < keys.Length; i++)
            {
                GetLevelRef(keys[i]) = MinSkillLevel;
                GetExperienceRef(keys[i]) = 0f;
            }

            ResetExtendedStats();
            ApplyAllHealthBonuses(false);
        }

        // ── Experience accumulation ──────────────────────────────────────────────────────────

        /// <summary>
        ///     Grants experience to any trainable stat. The single XP entry point for content and
        ///     systems that resolve their stat at runtime.
        /// </summary>
        public void RecordStatExperience(UnitStatKey key, float amount)
        {
            AddExperienceInternal(key, amount);
        }

        private void AddExperienceInternal(UnitStatKey key, float amount)
        {
            if (amount <= 0f)
            {
                LogXpDebug(key, $"SKIP add XP amount={amount:0.###}");
                return;
            }

            if (!UnitStatCatalog.IsTrainable(key))
            {
                LogXpDebug(key, "SKIP add XP — stat is retired and holds no level.");
                return;
            }

            var currentLevel = ReadLevel(key);
            if (currentLevel >= MaxSkillLevel)
            {
                LogXpDebug(key, $"SKIP add XP at max level {currentLevel}");
                return;
            }

            var (baseReq, growth) = GetProgressionConstants(key);
            ref var level = ref GetLevelRef(key);
            AddExperience(key, ref GetExperienceRef(key), ref level, amount,
                baseReq, growth,
                _ => RecomputeHealthIfScaling(key));

            if (level > currentLevel) RaiseSkillLeveled(key, currentLevel, level);
        }

        private void AddExperience(UnitStatKey key, ref float xp, ref int level, float amount,
            float baseReq, float growthPerLevel, Action<int> onLevelUp)
        {
            var startingXp = xp;
            var startingLevel = level;
            xp += amount;
            var leveledUp = false;

            while (level < MaxSkillLevel)
            {
                var required = EvaluateXpRequirement(key, level, baseReq, growthPerLevel);
                if (xp < required) break;
                xp -= required;
                level++;
                leveledUp = true;
                onLevelUp?.Invoke(level);
            }

            if (level >= MaxSkillLevel)
            {
                level = MaxSkillLevel;
                xp = 0f;
            }

            LogXpDebug(key,
                $"Applied +{amount:0.###} XP | level {startingLevel}->{level} | currentXP {startingXp:0.###}->{xp:0.###} | leveled={leveledUp}");
        }

        public float GetTotalExperienceEarned(UnitSkillType skillType)
        {
            return GetTotalStatExperienceEarned(skillType.ToStatKey());
        }

        public float GetTotalStatExperienceEarned(UnitStatKey key)
        {
            var level = ReadLevel(key);
            var currentXp = ReadExperience(key);
            var (baseReq, growthPerLevel) = GetProgressionConstants(key);

            var spentXp = 0f;
            for (var priorLevel = MinSkillLevel; priorLevel < level; priorLevel++)
                spentXp += EvaluateXpRequirement(key, priorLevel, baseReq, growthPerLevel);

            return Mathf.Max(0f, spentXp + currentXp);
        }

        private void RecomputeHealthIfScaling(UnitStatKey key)
        {
            if (!UnitStatCatalog.TryGetAttribute(key, out var attribute)) return;
            if (!IsHealthScalingAttribute(attribute)) return;

            ApplyAllHealthBonuses(false);
        }

        // ── Stamina ──────────────────────────────────────────────────────────────────────────

        private float _meleeStaminaWindowUntil;

        public float BaseMaxStamina => baseMaxStamina;

        /// <summary>
        ///     Restores a saved stamina pool and its current value.
        /// </summary>
        /// <remarks>
        ///     This is the load path. <see cref="SetStamina" /> means "choose the pool" and sets both the
        ///     pool and the current value; a save must not do that, or a unit saved tired rewrites its
        ///     pool down to the tired value and a full unit rewrites it up to the multiplied maximum.
        ///     A <paramref name="pool" /> of 0 means the save predates the pool, so the unit keeps its
        ///     own and only the current value is restored.
        /// </remarks>
        public void RestoreStamina(float pool, float current)
        {
            if (pool > 0f) baseMaxStamina = Mathf.Max(1f, pool);
            stamina = Mathf.Clamp(current, 0f, MaxStamina);
            StaminaChanged?.Invoke(stamina, MaxStamina);
        }

        public void SetStamina(float value)
        {
            baseMaxStamina = Mathf.Max(1f, value);
            stamina = baseMaxStamina;
            StaminaChanged?.Invoke(stamina, MaxStamina);
        }

        public void DrainStamina(float amount)
        {
            if (amount <= 0f) return;
            stamina = Mathf.Max(0f, stamina - amount);
            StaminaChanged?.Invoke(stamina, MaxStamina);
        }

        /// <summary>
        ///     Melee's drain: spends stamina without touching the sprint regen pause, and opens the
        ///     ~2 s "in melee" window in which UnitController regens at the WALKING rate (option A).
        /// </summary>
        public void DrainStaminaNoRegenDelay(float amount)
        {
            if (amount <= 0f) return;

            stamina = Mathf.Max(0f, stamina - amount);
            _meleeStaminaWindowUntil = Time.time + MeleeStaminaWindowSeconds;
            StaminaChanged?.Invoke(stamina, MaxStamina);
        }

        /// <summary>True for ~2 s after a melee swing or blocked hit (option A).</summary>
        public bool IsInMeleeStaminaWindow => Time.time < _meleeStaminaWindowUntil;

        public const float MeleeStaminaWindowSeconds = 2f;

        public void RegenStamina(float amount)
        {
            if (amount <= 0f) return;
            var max = MaxStamina;
            stamina = Mathf.Min(max, stamina + amount);
            StaminaChanged?.Invoke(stamina, max);
        }
    }
}
