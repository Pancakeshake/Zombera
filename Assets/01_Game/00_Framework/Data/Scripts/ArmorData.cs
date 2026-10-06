#region

using System;
using UnityEngine;
using UnityEngine.Serialization;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Inventory;

#endregion

namespace Zombera.Data
{
    /// <summary>
    ///     Armor tuning values consumed by EquipmentSystem and UnitHealth.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Data/Armor Data", fileName = "ArmorData")]
    public sealed class ArmorData : ScriptableObject
    {
        public string armorId;
        public string displayName;
        public EquipmentSlot equipSlot = EquipmentSlot.Chest;

        [Min(0f)] public float armorRating = 5f;

        [Tooltip("0-1 damage reduction per damage type while equipped.")]
        public ArmorDamageResistance[] damageResistances = Array.Empty<ArmorDamageResistance>();

        [Tooltip("Flat UnitStats bonuses applied while equipped.")]
        public ArmorStatBonus[] statBonuses = Array.Empty<ArmorStatBonus>();
    }

    [Serializable]
    public struct ArmorDamageResistance
    {
        public DamageType damageType;

        [Range(0f, 1f)]
        public float resistance;
    }

    [Serializable]
    public struct ArmorStatBonus
    {
        /// <summary>
        ///     Which stat this armour boosts.
        /// </summary>
        /// <remarks>
        ///     Typed as <see cref="UnitStatKey" />, the append-only persistence key, NOT as
        ///     <c>UnitSkillType</c>. This is serialized as a bare integer in every armour asset —
        ///     e.g. <c>Camouflage_Hex_Patter_Armor.asset</c> contains <c>skill: 9</c> — so keying it by
        ///     a tier enum would silently re-point every authored bonus the moment that tier is
        ///     re-cut. <c>UnitStatKey</c> pins the original values, so <c>9</c> still means Scavenging.
        /// </remarks>
        [FormerlySerializedAs("skill")]
        public UnitStatKey stat;

        public int flatBonus;
    }
}
