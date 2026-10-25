#if UNITY_EDITOR
// UmaWeaponRepair.Planner.cs
// Resolves a worklist entry into a complete, applyable plan.
//
// THE PLANNER IS THE ONLY THING THAT DECIDES WHAT HAPPENS. Report() prints the plan; the job applies the
// plan. There is no second code path that could disagree with the dry run, which is what makes "the dry
// run said X" a statement about what the repair will actually do.
//
// It reads the AssetDatabase and creates nothing. Every decision it cannot make with certainty becomes a
// Blocker or a LeftBehind entry - never a guess.

using System;
using System.Collections.Generic;
using UnityEditor;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        /// <summary>Resolves one worklist entry into a plan. Pure: no folders, no files, no dirty flags.</summary>
        private static WeaponRepairPlan BuildPlan(WeaponRepairEntry entry)
        {
            var plan = new WeaponRepairPlan
            {
                Entry = entry,
                Category = entry.Category ?? string.Empty,
                TargetRoot = WeaponsRoot + "/" + entry.Category + "/" + entry.ItemName,
                FlatFolder = WeaponsRoot + "/" + entry.ItemName
            };

            if (!TryResolveCategory(entry.Category, out var categoryValue, out var categoryReason))
            {
                plan.Block(categoryReason);
                return plan;
            }

            plan.CategoryValue = categoryValue;
            plan.TargetItemDefinitionPath = plan.TargetRoot + "/Data/" + entry.ItemName + ".asset";
            plan.TargetWeaponDataPath = plan.TargetRoot + "/Data/" + entry.ItemName + "_WeaponData.asset";
            plan.TargetIconPath = plan.TargetRoot + "/Icons/" + entry.ItemName + ".png";

            // All THREE assets this tool produces, not just the two files: an item whose WeaponData is still
            // missing fires nothing, so calling it repaired would lock that defect in permanently - the guard
            // is the only thing standing between a half-repaired item and every later run.
            plan.AlreadyRepaired = WeaponRepairAssets.Exists(plan.TargetItemDefinitionPath) &&
                                   WeaponRepairAssets.Exists(plan.TargetWeaponDataPath) &&
                                   WeaponRepairAssets.Exists(plan.TargetIconPath);

            var item = ResolveItemDefinition(plan, out plan.ResolvedItemDefinitionPath);
            ReadItemIdentity(plan, item);
            AddItemDefinitionAction(plan);
            AddDataActions(plan, item);
            AddIconAction(plan, item);
            AddSortActions(plan);
            ReconcileConsumedSources(plan);
            RefuseOnCollision(plan);
            CollectLeftBehind(plan);
            AddDuplicateNotes(plan);
            return plan;
        }

        /// <summary>
        ///     Relocates the <c>ItemDefinition</c> itself to <c>&lt;TargetRoot&gt;/Data/&lt;Item&gt;.asset</c>.
        ///     <para>
        ///     This is the action the whole tool exists for, and it must not be missed: without it the item
        ///     keeps its <c>Meshy_AI__&lt;timestamp&gt;_texture</c> filename in a legacy tree while its
        ///     <c>itemId</c> is rewritten in place - a badly-named file holding a good id - and the canonical
        ///     <c>Data/&lt;Item&gt;.asset</c> never exists, so the idempotency guard can never be satisfied and
        ///     every re-run proposes the repair again.
        ///     </para>
        ///     <para>
        ///     Emitted only when the resolved path is not already the target. That single condition also makes
        ///     the already-partly-repaired case safe: <see cref="ResolveItemDefinition" /> prefers the target
        ///     path, so when the asset is already in <c>Data/</c> this is a no-op rather than a move onto
        ///     itself (which the collision check would have refused).
        ///     </para>
        /// </summary>
        private static void AddItemDefinitionAction(WeaponRepairPlan plan)
        {
            if (string.IsNullOrEmpty(plan.ResolvedItemDefinitionPath))
                return;

            if (string.Equals(plan.ResolvedItemDefinitionPath, plan.TargetItemDefinitionPath,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            plan.Actions.Add(WeaponRepairAction.Move(
                WeaponRepairActionKind.MoveItemDefinition,
                plan.ResolvedItemDefinitionPath,
                plan.TargetItemDefinitionPath,
                "the ItemDefinition itself, relocated to the canonical Data/ folder and RENAMED to the item " +
                "name (AssetDatabase.MoveAsset preserves the GUID, so every reference keeps resolving)"));
        }

        /// <summary>
        ///     Maps the category NAME to its <c>WeaponCategory</c> int. By name, never by a hardcoded int, so
        ///     that reordering <c>WeaponCategory</c> cannot silently retune every weapon the tool creates.
        /// </summary>
        private static bool TryResolveCategory(string category, out int value, out string reason)
        {
            value = -1;
            var names = Enum.GetNames(typeof(Zombera.Combat.WeaponCategory));

            for (var i = 0; i < names.Length; i++)
            {
                if (!string.Equals(names[i], category, StringComparison.OrdinalIgnoreCase))
                    continue;

                value = (int)Enum.Parse(typeof(Zombera.Combat.WeaponCategory), names[i]);
                reason = null;
                return true;
            }

            reason = "'" + category + "' is not a WeaponCategory. Known: " + string.Join(", ", names) + ".";
            return false;
        }

        private static void ReadItemIdentity(WeaponRepairPlan plan, ItemDefinition item)
        {
            if (item == null)
                return;

            plan.ResolvedItemId = string.IsNullOrEmpty(item.itemId) ? "(empty)" : item.itemId;
            plan.ResolvedDisplayName = string.IsNullOrEmpty(item.displayName) ? "(empty)" : item.displayName;

            if (item.equippedWeaponData != null)
                plan.ResolvedWeaponDataPath = AssetDatabase.GetAssetPath(item.equippedWeaponData);
        }

        /// <summary>
        ///     Finds the <c>ItemDefinition</c>: first at the canonical target, then at the declared legacy
        ///     path. Never by GUID, so a re-imported asset is still found. A miss is a Blocker, not a guess -
        ///     and deliberately NOT a wider search, because the only thing a wider search could find is some
        ///     OTHER asset that happens to be named like this one.
        /// </summary>
        private static ItemDefinition ResolveItemDefinition(WeaponRepairPlan plan, out string resolvedPath)
        {
            var atTarget = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.TargetItemDefinitionPath);
            if (atTarget != null)
            {
                resolvedPath = plan.TargetItemDefinitionPath;
                return atTarget;
            }

            var declared = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.Entry.ItemDefinitionPath);
            if (declared != null)
            {
                resolvedPath = plan.Entry.ItemDefinitionPath;
                return declared;
            }

            resolvedPath = null;
            plan.Block("ItemDefinition NOT FOUND. Declared path '" + plan.Entry.ItemDefinitionPath +
                       "' does not load an ItemDefinition (it may have been moved, renamed or destroyed).");
            return null;
        }

        /// <summary>
        ///     Decides what happens to <c>equippedWeaponData</c>: MOVE the pre-existing asset, CREATE a
        ///     placeholder one, or nothing because it is already in place.
        /// </summary>
        private static void AddDataActions(WeaponRepairPlan plan, ItemDefinition item)
        {
            if (WeaponRepairAssets.Exists(plan.TargetWeaponDataPath))
                return;

            var declaredExisting = plan.Entry.ExistingWeaponDataPath;

            if (declaredExisting != null && !WeaponRepairAssets.Exists(declaredExisting))
            {
                plan.Block("the pre-existing WeaponData declared for this item ('" + declaredExisting +
                           "') does not exist, so it cannot be moved. Decide whether it was destroyed before " +
                           "re-running - this tool will not silently recreate tuning that was lost.");
                return;
            }

            if (declaredExisting != null && PointsAt(item, declaredExisting))
            {
                plan.Actions.Add(WeaponRepairAction.Move(
                    WeaponRepairActionKind.MoveWeaponData,
                    declaredExisting,
                    plan.TargetWeaponDataPath,
                    "existing WeaponData whose GUID the ItemDefinition already points at - MOVED so every " +
                    "reference keeps resolving"));

                // MOVED data is STAMPED but not retuned: its balance numbers are the only authored weapon
                // tuning in the project and must survive, while the category/profile fields are definitional
                // and are exactly what is wrong with it (50_Cal ships weaponCategory: 3 Melee against
                // animationProfileId: rifle). See CategoryStampReason.
                plan.Actions.Add(WeaponRepairAction.Move(
                    WeaponRepairActionKind.StampWeaponData,
                    declaredExisting,
                    plan.TargetWeaponDataPath,
                    CategoryStampReason(plan)));
                return;
            }

            plan.WeaponDataReferenceIsNull = item == null || item.equippedWeaponData == null;
            plan.WeaponDataReferenceIsDangling = !plan.WeaponDataReferenceIsNull &&
                                                 string.IsNullOrEmpty(plan.ResolvedWeaponDataPath);

            plan.Actions.Add(WeaponRepairAction.Move(
                WeaponRepairActionKind.CreateWeaponData,
                null,
                plan.TargetWeaponDataPath,
                TuningReason(plan) + " via ScriptableObject.CreateInstance<WeaponData>()"));
        }

        private static bool PointsAt(ItemDefinition item, string assetPath)
        {
            return item != null && item.equippedWeaponData != null &&
                   string.Equals(AssetDatabase.GetAssetPath(item.equippedWeaponData), assetPath,
                       StringComparison.OrdinalIgnoreCase);
        }

        private static string TuningReason(WeaponRepairPlan plan)
        {
            var which = plan.WeaponDataReferenceIsDangling
                ? "equippedWeaponData points at a GUID that resolves to NO asset"
                : "equippedWeaponData is null";
            return "NEW placeholder WeaponData (" + which + "); tuned from the PLACEHOLDER " +
                   "CategoryTuning table row [" + plan.CategoryValue + "] " + plan.Category;
        }

        /// <summary>
        ///     Why a MOVED WeaponData is stamped. Spelled out because it is the one field rewrite this tool
        ///     performs on authored data, and the dry run has to prove it rather than leave it to be inferred
        ///     from a code path.
        /// </summary>
        private static string CategoryStampReason(WeaponRepairPlan plan) =>
            "STAMP definitional fields on the moved asset: weaponCategory := " + plan.CategoryValue + " (" +
            plan.Category + "), animationProfileId := '" + plan.Category.ToLowerInvariant() +
            "', displayName and weaponId := '" + "weapon_" + plan.Entry.ItemName.ToLowerInvariant() +
            "_default'. Balance numbers (baseDamage/effectiveRange/fireRate/magazineSize/recoilForce/" +
            "spreadAngle/reloadTimeSeconds) are NOT touched on a moved asset - this is authored tuning.";

        /// <summary>
        ///     Reuses an icon the item ALREADY has. <c>50_Cal</c> is the live case: its <c>inventoryIcon</c>
        ///     is wired and resolving, but the sprite still sits in the legacy
        ///     <c>Assets/02_Shared/Art/InventoryIcons/Generated/</c> tree, while the canonical home - and the
        ///     one the melee weapons use - is <c>&lt;Item&gt;/Icons/&lt;Item&gt;.png</c>.
        ///     <para>
        ///     Moving it is strictly better than rendering a new one: the sprite is already this item's, and
        ///     <c>MoveAsset</c> preserves the GUID, so the existing <c>inventoryIcon</c> reference keeps
        ///     resolving without the field being written at all. The eight items whose <c>inventoryIcon</c> is
        ///     <c>{fileID: 0}</c> have no sprite to move and get one rendered.
        ///     </para>
        /// </summary>
        private static void AddIconAction(WeaponRepairPlan plan, ItemDefinition item)
        {
            if (item == null || item.inventoryIcon == null || WeaponRepairAssets.Exists(plan.TargetIconPath))
                return;

            var path = AssetDatabase.GetAssetPath(item.inventoryIcon);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                return;

            if (string.Equals(path, plan.TargetIconPath, StringComparison.OrdinalIgnoreCase))
                return;

            plan.Actions.Add(WeaponRepairAction.Move(
                WeaponRepairActionKind.MoveExistingIcon,
                path,
                plan.TargetIconPath,
                "the item's EXISTING inventory icon sprite, stranded in the legacy tree - MOVED rather than " +
                "re-rendered, so the GUID and the ItemDefinition reference to it are both preserved"));
        }

        /// <summary>
        ///     Records the declared duplicate, and - with a real query rather than only a declaration - any
        ///     OTHER <c>ItemDefinition</c> whose <c>equippedVisualPrefab</c> is the very prefab this item
        ///     uses. Both are reported; neither is touched.
        /// </summary>
        private static void AddDuplicateNotes(WeaponRepairPlan plan)
        {
            AddDeclaredDuplicate(plan);
            AddSameVisualDuplicates(plan);
        }

        private static void AddDeclaredDuplicate(WeaponRepairPlan plan)
        {
            var path = plan.Entry.DuplicateItemDefinitionPath;
            if (string.IsNullOrEmpty(path))
                return;

            if (!WeaponRepairAssets.Exists(path))
            {
                plan.Duplicates.Add(WeaponRepairLeftBehind.Because(path,
                    "DUPLICATE: declared as a duplicate of '" + plan.Entry.ItemName + "' but nothing exists " +
                    "at this path any more. Re-check the worklist before trusting it."));
                return;
            }

            plan.Duplicates.Add(WeaponRepairLeftBehind.Because(path,
                "DUPLICATE of '" + plan.Entry.ItemName + "' - REPORTED, NEVER REPAIRED, MOVED OR DELETED. " +
                plan.Entry.DuplicateReason));
        }

        /// <summary>
        ///     Finds OTHER <c>ItemDefinition</c>s that point at the same prefab as this item, and reports them.
        ///     <para>
        ///     RESTRICTED TO A PREFAB THAT LIVES UNDER THIS ITEM'S FLAT FOLDER, and that restriction is what
        ///     makes the check useful rather than noisy. A prefab loose in an item's own folder, pointed at by
        ///     two ItemDefinitions, is a split identity - the 50_Cal / 50_Cal_Wrapper case exactly. A prefab
        ///     in the shared library under <c>Assets/02_Shared/Prefabs/Systems/Weapons/</c> is deliberately
        ///     reused (variants of one gun family share a base), so flagging that would drown the real finding
        ///     in false positives and train a reader to ignore the section.
        ///     </para>
        /// </summary>
        private static void AddSameVisualDuplicates(WeaponRepairPlan plan)
        {
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.ResolvedItemDefinitionPath);
            if (item == null || item.equippedVisualPrefab == null)
                return;

            var visualPath = AssetDatabase.GetAssetPath(item.equippedVisualPrefab);
            if (string.IsNullOrEmpty(visualPath) ||
                !visualPath.StartsWith(plan.FlatFolder + "/", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var guids = AssetDatabase.FindAssets("t:ItemDefinition");

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (IsAlreadyNoted(plan, path))
                    continue;

                var other = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
                if (other == null || other.equippedVisualPrefab != item.equippedVisualPrefab)
                    continue;

                plan.Duplicates.Add(WeaponRepairLeftBehind.Because(path,
                    "DUPLICATE by shared equippedVisualPrefab: itemId '" + other.itemId + "' also points at " +
                    visualPath + ", which lives inside " + plan.FlatFolder +
                    " (so it is not a shared-library prefab). REPORTED, never touched."));
            }
        }

        private static bool IsAlreadyNoted(WeaponRepairPlan plan, string path)
        {
            if (string.Equals(path, plan.Entry.ItemDefinitionPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, plan.TargetItemDefinitionPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            for (var i = 0; i < plan.Duplicates.Count; i++)
            {
                if (string.Equals(plan.Duplicates[i].Path, path, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Fills <see cref="WeaponRepairPlan.Collisions" />. Two things collide: a destination another
        ///     planned action already claims, and a destination that ALREADY EXISTS on disk.
        ///     <para>
        ///     Both are fatal for the item, and that is the point. <c>AssetDatabase.MoveAsset</c> overwrites
        ///     without asking, so an undetected collision is indistinguishable from a delete - and a previous
        ///     migration in this project destroyed 50_Cal_Wrapper.asset by exactly that route.
        ///     </para>
        /// </summary>
        private static void RefuseOnCollision(WeaponRepairPlan plan)
        {
            var claimed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < plan.Actions.Count; i++)
            {
                var action = plan.Actions[i];

                // Neither of these claims a PATH, so neither can collide on one. CreateWeaponData has no
                // source, and StampWeaponData writes fields in place - its Destination merely names the asset
                // it edits, which MoveWeaponData has already claimed. Treating the latter as a claim made
                // every moved-WeaponData item collide with itself.
                if (!ChangesPath(action.Kind))
                    continue;

                if (claimed.TryGetValue(action.Destination, out var firstSource))
                {
                    plan.Collisions.Add(action.Destination + "  claimed by BOTH '" + firstSource + "' and '" +
                                        action.Source + "'");
                    continue;
                }

                claimed[action.Destination] = action.Source;

                // Not a collision when the file is already exactly where it belongs.
                if (string.Equals(action.Source, action.Destination, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (WeaponRepairAssets.Exists(action.Destination))
                {
                    plan.Collisions.Add(action.Destination + "  ALREADY EXISTS; '" + action.Source +
                                        "' would overwrite it");
                }
            }
        }

        /// <summary>True when applying this action relocates a file, and so can collide with another.</summary>
        private static bool ChangesPath(WeaponRepairActionKind kind) => kind switch
        {
            WeaponRepairActionKind.MoveItemDefinition => true,
            WeaponRepairActionKind.MoveWeaponData => true,
            WeaponRepairActionKind.MoveExistingIcon => true,
            WeaponRepairActionKind.SortFile => true,
            _ => false
        };

        /// <summary>
        ///     Claims SOURCES, then drops a second path-changing action that consumes a file another action
        ///     already moves. <see cref="RefuseOnCollision" /> claims destinations only, so without this pass
        ///     one file can be planned twice.
        ///     <para>
        ///     The live shape is an item whose existing inventory icon PNG sits in its own flat folder:
        ///     <see cref="AddIconAction" /> plans it to <c>Icons/</c> while <see cref="AddSortActions" /> plans
        ///     the same file to <c>Material/</c>. Neither destination exists, so no collision is raised; at
        ///     apply time the sorter's move then fails because the icon move already took the file, and
        ///     <c>ApplyFullRepair</c> stops on that first failure - before the stamp, the icon capture and the
        ///     registration - leaving the item half-moved until a re-run.
        ///     </para>
        ///     <para>
        ///     The FIRST action in the plan owns the source, and <c>BuildPlan</c> adds actions in apply order
        ///     (item definition, data, icon, sort), which is the order <c>SortedForApply</c> uses. So the file
        ///     is moved exactly once, to the icon's canonical home, and it is still accounted for: the
        ///     surviving action names it, so <see cref="CollectLeftBehind" /> does not report it as left in
        ///     place. The dropped action's intent is recorded on the survivor rather than discarded silently.
        ///     </para>
        /// </summary>
        private static void ReconcileConsumedSources(WeaponRepairPlan plan)
        {
            var consumed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < plan.Actions.Count; i++)
            {
                var action = plan.Actions[i];
                if (!ChangesPath(action.Kind) || string.IsNullOrEmpty(action.Source))
                    continue;

                if (!consumed.TryGetValue(action.Source, out var ownerIndex))
                {
                    consumed[action.Source] = i;
                    continue;
                }

                plan.Actions[ownerIndex].Reason += "  DROPPED duplicate plan: the flat-folder sorter would " +
                                                   "also have moved this same file to '" + action.Destination +
                                                   "' as " + action.Kind + ". A source can be MOVED only once, " +
                                                   "so that second action is not planned.";
                plan.Actions.RemoveAt(i);
                i--;
            }
        }

        /// <summary>
        ///     Everything still in the flat folder that the plan will not move, with the reason, so the dry run
        ///     accounts for every file rather than silently ignoring the ones it cannot place.
        /// </summary>
        private static void CollectLeftBehind(WeaponRepairPlan plan)
        {
            if (!WeaponRepairAssets.FolderExists(plan.FlatFolder) ||
                string.Equals(plan.FlatFolder, plan.TargetRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < plan.Actions.Count; i++)
            {
                if (plan.Actions[i].Source != null)
                    planned.Add(plan.Actions[i].Source);
            }

            var files = EnumerateFlatFolderFiles(plan.FlatFolder);
            for (var i = 0; i < files.Count; i++)
            {
                if (planned.Contains(files[i]))
                    continue;

                var name = System.IO.Path.GetFileNameWithoutExtension(files[i]);
                var extension = System.IO.Path.GetExtension(files[i]);
                if (!TryClassify(plan, name, extension, out _, out var reason))
                    plan.LeftBehind.Add(WeaponRepairLeftBehind.Because(files[i], reason));
            }
        }
    }
}
#endif
