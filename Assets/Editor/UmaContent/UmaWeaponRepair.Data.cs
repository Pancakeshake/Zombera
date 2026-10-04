#if UNITY_EDITOR
// UmaWeaponRepair.Data.cs
// Creating the WeaponData, the PLACEHOLDER tuning, and the ItemDefinition's identity fields.
//
// THE TUNING TABLE IS THE ONE THING HERE TO TUNE. Eight of the nine weapons have no WeaponData at all -
// their equippedWeaponData GUID resolves to nothing - so without a value here WeaponSystem receives a null
// and the weapon fires nothing. The numbers in CategoryTuning (UmaWeaponRepair.Plan.cs) are PLAUSIBLE
// SIBLINGS of the three weapon stats that actually ship, not balance data, and they are marked as such at
// the table itself and in every report this tool writes.
//
// The table is written through a SerializedObject rather than by direct field assignment so the values land
// exactly as the Inspector would write them - including the [Range(0,45)] clamp on spreadAngle, which a
// plain assignment bypasses.

using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        private static readonly string[] TuningFields =
        {
            "baseDamage", "effectiveRange", "fireRate", "magazineSize",
            "recoilForce", "spreadAngle", "reloadTimeSeconds"
        };

        private static bool ApplyCreateWeaponData(WeaponRepairPlan plan, StringBuilder builder)
        {
            if (WeaponRepairAssets.Exists(plan.TargetWeaponDataPath))
            {
                builder.AppendLine("  weaponData: already exists at " + plan.TargetWeaponDataPath);
                return true;
            }

            UmaFolderUtility.EnsureFolder(System.IO.Path.GetDirectoryName(plan.TargetWeaponDataPath)
                ?.Replace('\\', '/'));

            var weapon = global::UnityEngine.ScriptableObject.CreateInstance<WeaponData>();
            weapon.name = plan.Entry.ItemName + "_WeaponData";
            AssetDatabase.CreateAsset(weapon, plan.TargetWeaponDataPath);

            ApplyIdentity(weapon, plan, builder);
            ApplyBalanceTable(weapon, plan, builder);
            builder.AppendLine("  created weaponData " + plan.TargetWeaponDataPath + "  weaponId=" +
                               weapon.weaponId + " category=" + weapon.weaponCategory + " profile=" +
                               weapon.animationProfileId);
            return true;
        }

        /// <summary>
        ///     Rewrites the DEFINITIONAL fields of a <c>WeaponData</c> that already existed and is only being
        ///     moved into place. Balance numbers are deliberately left alone - see
        ///     <see cref="ApplyBalanceTable" />.
        ///     <para>
        ///     This runs on the MOVE path as well as the create path, and that is required rather than tidy:
        ///     the shipped <c>50_Cal</c> asset has <c>weaponCategory: 3</c> (Melee) while its
        ///     <c>animationProfileId</c> is <c>rifle</c> and the item is a rifle. Moving it without stamping
        ///     would relocate a weapon that still declares the wrong category.
        ///     </para>
        /// </summary>
        private static void ApplyIdentity(WeaponData weapon, WeaponRepairPlan plan, StringBuilder builder)
        {
            var previousCategory = weapon.weaponCategory;

            weapon.weaponId = "weapon_" + plan.Entry.ItemName.ToLowerInvariant() + "_default";
            weapon.displayName = plan.Entry.ItemName;
            weapon.weaponCategory = (Zombera.Combat.WeaponCategory)plan.CategoryValue;

            // Convention, not invention: the LOWERCASE CATEGORY NAME selects the animation set. The values
            // that ship today are 'melee', 'rifle' and 'bow'; 'pistol' and 'shotgun' are correct but have no
            // shipped example yet, because no pistol or shotgun ever had a working WeaponData.
            weapon.animationProfileId = plan.Category.ToLowerInvariant();

            EditorUtility.SetDirty(weapon);

            if (previousCategory != weapon.weaponCategory)
            {
                builder.AppendLine("  weaponData category CORRECTED " + (int)previousCategory + " (" +
                                   previousCategory + ") -> " + (int)weapon.weaponCategory + " (" +
                                   weapon.weaponCategory + ")");
            }
        }

        /// <summary>
        ///     Writes the PLACEHOLDER tuning row. APPLIED ONLY TO A NEWLY CREATED asset - a moved asset keeps
        ///     its authored numbers, because the placeholder table is not an improvement on real tuning.
        /// </summary>
        private static void ApplyBalanceTable(WeaponData weapon, WeaponRepairPlan plan, StringBuilder builder)
        {
            var serialized = new SerializedObject(weapon);
            for (var i = 0; i < TuningFields.Length; i++)
            {
                // A null-conditional cannot appear on the left of an assignment, and a renamed serialized
                // field must not become a silent no-op - so a miss is reported.
                var property = serialized.FindProperty(TuningFields[i]);
                if (property == null)
                {
                    builder.AppendLine("  WARNING serialized field '" + TuningFields[i] +
                                       "' not found on WeaponData; that value keeps its default.");
                    continue;
                }

                property.floatValue = CategoryTuning[plan.CategoryValue][i];
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(weapon);
            builder.AppendLine("  tuning (PLACEHOLDER row [" + plan.CategoryValue + "] " + plan.Category + "): " +                               TuningColumns[0] + "=" + Format(weapon.baseDamage) +
                               " " + TuningColumns[1] + "=" + Format(weapon.effectiveRange) +
                               " " + TuningColumns[2] + "=" + Format(weapon.fireRate) +
                               " " + TuningColumns[3] + "=" + weapon.magazineSize +
                               " " + TuningColumns[4] + "=" + Format(weapon.recoilForce) +
                               " " + TuningColumns[5] + "=" + Format(weapon.spreadAngle) +
                               " " + TuningColumns[6] + "=" + Format(weapon.reloadTimeSeconds));
        }

        private static string Format(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        ///     Stamps the definitional fields on a <c>WeaponData</c> that was MOVED rather than created. The
        ///     asset is loaded from its destination because the move has already run (this action sorts after
        ///     <see cref="WeaponRepairActionKind.MoveWeaponData" />).
        /// </summary>
        private static bool ApplyStampWeaponData(
            WeaponRepairPlan plan,
            WeaponRepairAction action,
            StringBuilder builder)
        {
            var weapon = AssetDatabase.LoadAssetAtPath<WeaponData>(action.Destination);
            if (weapon == null)
            {
                builder.AppendLine("  FAILED stamp: no WeaponData loads at " + action.Destination + ".");
                return false;
            }

            ApplyIdentity(weapon, plan, builder);
            builder.AppendLine("  weaponData stamped weaponId=" + weapon.weaponId + " displayName=" +
                               weapon.displayName + " category=" + (int)weapon.weaponCategory + " (" +
                               weapon.weaponCategory + ") profile=" + weapon.animationProfileId);
            builder.AppendLine("  weaponData balance PRESERVED dmg=" + Format(weapon.baseDamage) +
                               " range=" + Format(weapon.effectiveRange) + " fireRate=" +
                               Format(weapon.fireRate) + " mag=" + weapon.magazineSize);
            return true;
        }

        /// <summary>
        ///     Writes the item's identity fields and re-points <c>equippedWeaponData</c> at the asset that is
        ///     now in <c>Data/</c>. <paramref name="source" /> is the pre-move reference and is used ONLY to
        ///     recover a <c>displayName</c> this tool did not have to invent.
        ///     <para>
        ///     <c>equippedVisualPrefab</c> is deliberately NOT touched. For eight of the nine it points into
        ///     the shared prefab library under <c>Assets/02_Shared/Prefabs/Systems/Weapons/</c>, which is
        ///     referenced by GUID from many places; moving or rewriting it is out of scope here.
        ///     </para>
        /// </summary>
        private static void StampItemDefinition(
            ItemDefinition item,
            WeaponRepairPlan plan,
            ItemDefinition source,
            StringBuilder builder)
        {
            var previousId = item.itemId;
            item.itemId = "weapon_" + plan.Entry.ItemName.ToLowerInvariant();
            item.displayName = ChooseDisplayName(plan, source);
            item.itemType = ItemType.Weapon;
            item.enforceSpecificEquipSlot = true;
            item.forcedEquipSlot = EquipmentSlot.PrimaryWeapon;

            var weapon = AssetDatabase.LoadAssetAtPath<WeaponData>(plan.TargetWeaponDataPath);
            if (weapon != null)
                item.equippedWeaponData = weapon;
            else
                builder.AppendLine("  WARNING no WeaponData at " + plan.TargetWeaponDataPath +
                                   "; equippedWeaponData left as it was.");

            EditorUtility.SetDirty(item);
            builder.AppendLine("  itemDefinition itemId " + (previousId ?? "(null)") + " -> " + item.itemId +
                               "  itemType=" + (int)item.itemType);
            builder.AppendLine("  itemDefinition displayName=" + item.displayName + "  equippedWeaponData=" +
                               (weapon != null ? AssetDatabase.GetAssetPath(weapon) : "(unchanged)"));
        }

        /// <summary>
        ///     Keeps a human-authored name and replaces an import-generated one. Six of the nine items are
        ///     still called "Meshy AI  0524081057 texture" - the FBX importer's folder name, which nobody
        ///     chose. Those are replaced with the item name. This is the one judgement call the tool makes
        ///     about text, so it is stated here rather than buried in a ternary.
        /// </summary>
        private static string ChooseDisplayName(WeaponRepairPlan plan, ItemDefinition source)
        {
            var current = source != null ? source.displayName : null;
            if (string.IsNullOrWhiteSpace(current))
                return plan.Entry.ItemName;

            return LooksImportGenerated(current) ? plan.Entry.ItemName : current;
        }

        private static bool LooksImportGenerated(string displayName) =>
            displayName.IndexOf("Meshy", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            displayName.IndexOf("_texture", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
#endif
