using UnityEngine;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        public void SetStrengthBaseHealth(float baseMaxHealth, bool refillCurrentHealth)
        {
            _strengthBaseMaxHealth = Mathf.Max(1f, baseMaxHealth);
            _hasStrengthBaseHealth = true;
            ApplyAllHealthBonuses(refillCurrentHealth);
        }

        /// <summary>
        ///     Recomputes max health from the stats that scale it.
        /// </summary>
        /// <remarks>
        ///     Toughness used to be a third multiplier here, alongside Strength and Constitution —
        ///     which is precisely what made Constitution, Endurance and Toughness read as three names
        ///     for hit points. Toughness is no longer a leveled stat and now reaches survivability
        ///     only through damage reduction; see <c>Effects.GetToughnessDamageReduction</c>.
        /// </remarks>
        private void ApplyAllHealthBonuses(bool refillCurrentHealth)
        {
            if (unitHealth == null) return;

            var baseMax = GetBaseHealthForScaling();
            var targetMaxHealth = baseMax
                                  * GetHealthMultiplier(UnitAttributeType.Strength, strengthHealthBonusPerLevelPercent)
                                  * GetHealthMultiplier(UnitAttributeType.Constitution, constitutionHealthBonusPerLevelPercent)
                                  * GetBodyMaxHealthMultiplier();

            unitHealth.SetMaxHealth(targetMaxHealth, refillCurrentHealth);
        }

        private float GetBaseHealthForScaling()
        {
            CacheStrengthBaseHealthIfNeeded();
            return _strengthBaseMaxHealth;
        }

        private float GetHealthMultiplier(UnitAttributeType attribute, float bonusPercentPerLevel)
        {
            var t = SkillT(GetLevelRef(attribute.ToStatKey()));
            return 1f + t * (MaxSkillLevel - MinSkillLevel) * bonusPercentPerLevel * 0.01f;
        }

        private void CacheStrengthBaseHealthIfNeeded()
        {
            if (_hasStrengthBaseHealth || unitHealth == null) return;

            _strengthBaseMaxHealth = Mathf.Max(1f, unitHealth.MaxHealth);
            _hasStrengthBaseHealth = true;
        }
    }
}
