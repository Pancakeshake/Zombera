using System;
using UnityEngine;

namespace Zombera.Combat
{
    /// <summary>
    ///     Optional Resources-backed override for <see cref="CombatSwingCatalog" />. Step 13 creates the asset from
    ///     <see cref="CombatSwingCatalog.CreateDefaultRows" />; when no asset exists the code defaults apply, so the
    ///     listener and the manager always read the same rows.
    /// </summary>
    [CreateAssetMenu(fileName = "CombatSwingCatalog", menuName = "Zombera/Combat Swing Catalog")]
    public sealed class CombatSwingCatalogAsset : ScriptableObject
    {
        /// <summary>Resources folder name the catalog is loaded from.</summary>
        public const string ResourcesName = "CombatSwingCatalog";

        [SerializeField] private CombatSwingRow[] rows = Array.Empty<CombatSwingRow>();

        [SerializeField] [Range(0f, 1f)] private float zombieAltAttackChance = CombatSwingCatalog.ZombieAltAttackChance;

        public CombatSwingRow[] Rows => rows ?? Array.Empty<CombatSwingRow>();

        public float ZombieAltAttackChance => zombieAltAttackChance;

        public static CombatSwingCatalogAsset LoadFromResources()
        {
            return Resources.Load<CombatSwingCatalogAsset>(ResourcesName);
        }

        /// <summary>Populates a freshly created asset. Used by the apply script, never at runtime.</summary>
        public void Initialize(CombatSwingRow[] catalogRows, float altAttackChance)
        {
            rows = catalogRows ?? Array.Empty<CombatSwingRow>();
            zombieAltAttackChance = Mathf.Clamp01(altAttackChance);
        }
    }
}
