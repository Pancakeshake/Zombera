#if UNITY_EDITOR
// UmaContentPipelineRegistry.cs
// Source of truth for the UMA content pipeline: the category vocabulary, the EquipmentSlot ->
// wardrobe slot mapping, the canonical per-item folder layout, and the id scheme.
//
// It also VALIDATES, which is the part that earns its place. The mapping shipped for months with
// EquipmentSlot.Belt -> "Belt" - a slot that does not exist on either playable race, where the real
// name is "Waist". DynamicCharacterAvatar.SetSlot does nothing at all when the slot is unknown, so
// every belt item equipped into a void and nothing logged. A declaration cannot catch that; a
// comparison against the race assets can.

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>Declarations and validation for the UMA content pipeline.</summary>
    public static partial class UmaContentPipelineRegistry
    {
        /// <summary>The races the game actually spawns. See CharacterCreatorProfileSyncHelper.</summary>
        public static readonly string[] PlayableRaces = { "HumanMale", "HumanFemale" };

        private static readonly Dictionary<string, string> RaceAssetPaths = new()
        {
            { "HumanMale", "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset" },
            { "HumanFemale", "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset" }
        };

        // ------------------------------------------------------------------ folder layout

        public const string ClothingRoot = "Assets/01_Game/03_Characters/Clothing";
        public const string WeaponsRoot = "Assets/01_Game/05_Combat/Weapons";

        /// <summary>
        ///     Subfolders every item folder carries. Matches the shipped T-Shirt1 layout
        ///     (<c>Data/ Material/ Model/ Wrappers/</c> plus a root prefab) and adds the two it lacked:
        ///     <c>Icons/</c> for the captured sprite and <c>UMA_&lt;Item&gt;/</c> for the UMA assets.
        /// </summary>
        public static readonly string[] ItemSubfolders = { "Data", "Icons", "Material", "Model", "Wrappers" };

        /// <summary>Where an item's UMA slot, overlay and wardrobe recipe live. Never under Assets/UMA.</summary>
        public static string UmaSubfolderName(string itemName) => "UMA_" + itemName;

        /// <summary>Clothing item folder: Clothing/&lt;wardrobeSlot&gt;/&lt;Item&gt;.</summary>
        public static string ClothingItemFolder(string wardrobeSlot, string itemName) =>
            ClothingRoot + "/" + wardrobeSlot + "/" + itemName;

        /// <summary>Weapon item folder: Weapons/&lt;WeaponCategory&gt;/&lt;Item&gt;.</summary>
        public static string WeaponItemFolder(string weaponCategory, string itemName) =>
            WeaponsRoot + "/" + weaponCategory + "/" + itemName;

        // ------------------------------------------------------------------ id scheme

        /// <summary>
        ///     Item id prefix by category, following the shipped example
        ///     (<c>clothes_chest_t_shirt1_t_shirt1</c>, <c>armor_chest_t_shirt1_t_shirt1</c>):
        ///     <c>{prefix}_{slot}_{name}</c>, lowercased, spaces to underscores.
        /// </summary>
        public const string ItemIdPrefix = "clothes";

        public const string ArmorIdPrefix = "armor";
        public const string WeaponIdPrefix = "weapon";

        /// <summary>Builds an id in the project's existing style. Keeps ids deterministic across re-runs.</summary>
        public static string BuildId(string prefix, string category, string itemName) =>
            (prefix + "_" + category + "_" + itemName).ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

        /// <summary>
        ///     <c>ItemDefinition.itemId</c> for a weapon. Read off the shipped asset, which uses
        ///     <c>weapon_katana</c> - the CATEGORY is deliberately absent, unlike the clothing convention
        ///     (<c>clothes_chest_t_shirt1_t_shirt1</c>).
        /// </summary>
        public static string BuildWeaponItemId(string itemName) =>
            ("weapon_" + itemName).ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

        /// <summary><c>WeaponData.weaponId</c>. The shipped asset uses <c>weapon_katana_default</c>.</summary>
        public static string BuildWeaponDataId(string itemName) => BuildWeaponItemId(itemName) + "_default";

        /// <summary>
        ///     Animator profile id. The shipped Katana uses the lowercase category name (<c>melee</c>), which
        ///     is what selects the matching animation set.
        /// </summary>
        public static string BuildAnimationProfileId(string weaponCategory) =>
            (weaponCategory ?? string.Empty).ToLowerInvariant();

        // ------------------------------------------------------------------ races

        /// <summary>
        ///     Loads a playable race's <c>RaceData</c>, or null when the race is unknown or the asset is
        ///     missing. The race assets are BINARY (<c>RaceData</c> uses <c>[PreferBinarySerialization]</c>),
        ///     so their slots can only be read through the Unity API - never by text search.
        /// </summary>
        public static RaceData LoadRaceData(string raceName)
        {
            if (string.IsNullOrEmpty(raceName)) return null;
            return RaceAssetPaths.TryGetValue(raceName, out var path)
                ? AssetDatabase.LoadAssetAtPath<RaceData>(path)
                : null;
        }

        // ------------------------------------------------------------------ reverse lookups

        /// <summary>
        ///     The shared-colour name a tinted garment uses, derived PER ITEM.
        ///     <para>
        ///     Colour variants work by naming a colour rather than shipping a texture, and UMA merges shared
        ///     colours BY NAME across everything an avatar wears. That makes the name a namespace, and a single
        ///     shared name for every garment is a BUG rather than a feature: a Red T-shirt and a Blue T-shirt
        ///     both use "Cloth", so whichever colour was set last tints both. Measured symptom - every shirt in
        ///     the project rendering the same colour, including ones with no variant of their own.
        ///     </para>
        ///     <para>
        ///     Deriving the name from the item keeps each item's colour its own, and still leaves it nameable
        ///     at runtime for a dye system: <c>SetColor(TintColourNameFor("T-shirt"), c)</c>.
        ///     </para>
        ///     <para>
        ///     Measured path, which is why the name matters at all:
        ///     <c>UMAGeneratorPro</c> sets <c>baseColor = overlay0.colorData.color</c>, and
        ///     <c>UMAPackedRecipeBase</c> only stores a colour for an overlay whose <c>colorData</c> matches an
        ///     entry of <c>recipe.sharedColors</c> BY NAME AND EQUALITY. An overlay with no name binds to
        ///     nothing and the tint is silently lost.
        ///     </para>
        /// </summary>
        public static string TintColourNameFor(string itemName) =>
            string.IsNullOrEmpty(itemName) ? "Cloth" : "Cloth_" + itemName;

        /// <summary>
        ///     Body-slot NAME FRAGMENTS to hide when a garment occupies a wardrobe slot.
        ///     <para>
        ///     A wardrobe recipe's <c>Hides</c> entries must be <c>SlotDataAsset.slotName</c> values from the
        ///     race's BASE RECIPE - that is literally how the recipe editor builds its picker. These are
        ///     fragments, resolved per race through <c>UmaRaceSkeleton.FindBodySlots</c>, because the male and
        ///     female base recipes name their slots differently and hardcoding one race's names would hide
        ///     nothing on the other. A wardrobe slot with no entry hides nothing, which is correct for capes
        ///     and shoulders: there is no base body slot underneath them to remove.
        ///     </para>
        ///     <para>
        ///     <b><c>Chest</c> DELIBERATELY HIDES NOTHING, and that is a correction.</b> It used to return
        ///     <c>"Torso"</c>, which resolved to <c>MaleTorso</c> - and that slot is not just a torso. Measured,
        ///     it owns 27 bones and 758 vertices including the whole arm: <c>LeftArmAdjust</c>,
        ///     <c>LeftForeArmAdjust</c>, <c>LeftForeArmTwistAdjust</c>, <c>LeftHand</c> and the mirrored right
        ///     side. Hiding it to stop the body poking through a shirt therefore also deleted the ARMS, leaving
        ///     the hands floating. A short-sleeved garment cannot hide that slot.
        ///     </para>
        ///     <para>
        ///     UMA's own content agrees and is the precedent: of 99 stock wardrobe recipes, every shirt-type
        ///     garment hides nothing - <c>MaleShirt1/2/3</c>, <c>FemaleShirt1/2/3/4</c>, <c>GirlShirt1</c>,
        ///     <c>MaleChallengerTorso</c>, <c>ToonCropTShirt1</c> and <c>FemaleTankTop</c> all leave the body
        ///     intact. <c>Hides</c> is only used by garments that REPLACE the body part - <c>MaleJeans</c> and
        ///     <c>MalePants</c> hide <c>MaleLegs</c>, gloves hide <c>MaleHands</c>, shoes hide <c>MaleFeet</c>,
        ///     and the full-body <c>MaleRobe</c>/<c>ClothRobeRecipe</c> hide <c>MaleTorso,MaleLegs</c>. The one
        ///     shirt that trims the body at all is <c>MaleHoodie</c>, and it uses a per-triangle
        ///     <c>MeshHideAsset</c> on the neck rather than a whole-slot <c>Hides</c>.
        ///     </para>
        ///     <para>
        ///     So a garment that genuinely replaces the torso has to say so explicitly; it must not inherit
        ///     that from occupying the Chest slot. If per-triangle trimming is ever needed, the mechanism is
        ///     <c>pUMATextRecipe.MeshHideAssets</c> -> <c>MeshHideAsset</c>, which hides triangles of a named
        ///     slot and leaves the rest of it alone.
        ///     </para>
        /// </summary>
        public static IReadOnlyList<string> BodySlotFragmentsToHide(string wardrobeSlot, string itemName = null)
        {
            switch (wardrobeSlot)
            {
                // Helmet DELIBERATELY HIDES NOTHING - the same correction Chest needed, for the same reason.
                //
                // It used to return "Head", which on HumanMale resolves to the base slot 'M_High poly Head'.
                // That slot is not a helmet-shaped hole, it is THE ENTIRE HEAD - face, eyes, mouth and the 18
                // expression bones. MEASURED on the Camo_Hat built through this pipeline: the recipe shipped
                // with `Hides: M_High poly Head` and UmaVerifyStage reported the worn avatar as
                // verts 6336 -> 4460, bones 111 -> 93. The hat contributes ~1324 verts, so hiding the head
                // removed ~3200 - more than the hat adds, which is why Verify failed it with "the recipe
                // contributed no geometry". A cap that sits ON the head cannot hide the head.
                //
                // UMA's own content agrees: of 99 stock recipes none of the headwear hides the head, and the
                // base recipes declare no hair slot for a helmet to hide instead (male base slots are
                // MaleTorso, MaleFeet, MaleHands, MaleLegs, Head, MaleEyes, MaleInnerMouth). So there is
                // nothing here that a cap SHOULD hide.
                //
                // A garment that genuinely encloses the head - a full-face riot or motorcycle helmet - must
                // therefore say so explicitly rather than inherit it from occupying the Helmet slot. The
                // mechanism for that does not exist yet; see BodySlotFragmentsToHide's remarks above, which
                // already commit to the same rule for the torso.
                case "Legs": return new[] { "Legs" };
                // Feet keeps the fragment unless the item is named in ItemsKeepingFeet - see
                // UmaContentPipelineRegistry.FeetHiding.cs and its KeepsFeet helper.
                case "Feet": return KeepsFeet(itemName) ? new string[0] : new[] { "Feet" };
                case "Hands": return new[] { "Hands" };
                default: return new string[0];
            }
        }

        /// <summary>
        ///     Items that must hide the body's Torso region, opted in BY NAME.
        ///     <para>
        ///     WHY PER ITEM AND NOT PER WARDROBE SLOT. Occupying Chest says nothing about whether a
        ///     garment covers the body enough to justify not drawing it. Both answers are measured:
        ///     </para>
        ///     <para>
        ///     A LOOSE, COARSE garment needs the hide. MaleHoodie_RT is a 3.2k-vertex shell sitting
        ///     4-20 mm off the body, and the body surface breaks through it between vertices; measured,
        ///     its worn avatar draws 9582 vertices without the tag and 9172 with it, and the render shows
        ///     skin patches across the chest and shoulders without it. UMA's own MaleHoodie_Recipe carries
        ///     the tag for the same reason.
        ///     </para>
        ///     <para>
        ///     A TIGHT garment must NOT. Hiding the Torso also removes a fragment of MaleTorso that
        ///     carries arm geometry, which is left floating beside the hand - measured on Shirt_Shell,
        ///     which needed no hide once its fit was corrected and renders cleanly with the whole body
        ///     intact.
        ///     </para>
        /// </summary>
        private static readonly HashSet<string> ItemsHidingTorso = new()
        {
            "MaleHoodie_RT"
        };

        /// <summary>
        ///     Resolves <c>HideTags</c> - UMA's THIRD hiding mechanism, and the one this project was missing.
        ///     <para>
        ///     There are three, and they are not interchangeable: <c>Hides</c> removes a whole base-recipe slot by
        ///     name; <c>MeshHideAssets</c> removes individual triangles of a named slot; and <c>HideTags</c>
        ///     removes every body slot carrying a matching tag. The remarks above correctly established that
        ///     UMA's shirt-type garments hide no SLOTS - but that is only two of the three mechanisms, so Chest
        ///     was left returning nothing at all.
        ///     </para>
        ///     <para>
        ///     MEASURED against UMA's own MaleHoodie, which is the precedent: a full-depth recipe diff between it
        ///     and an identical garment built by this pipeline showed <c>MeshHideAssets = 1</c>,
        ///     <c>HideTags = 1</c>, and <c>Hides = 0</c> on the stock side. The tag is <c>"Torso"</c> - printed
        ///     directly from the asset. <c>Hides</c> being empty on BOTH is what made two earlier explanations
        ///     wrong.
        ///     </para>
        ///     <para>
        ///     HOW COSTLY OMITTING IT IS depends on the garment, and that is why the decision moved to
        ///     <see cref="ItemsHidingTorso" />: measured on a loose hoodie it is the difference between a clean
        ///     render and skin patches across the chest, and on a tight shirt it is the difference between a
        ///     clean render and a floating fragment beside the hand.
        ///     </para>
        /// </summary>
        public static IReadOnlyList<string> BodyTagsToHide(string wardrobeSlot, string itemName)
        {
            // The wardrobe slot is deliberately NOT consulted: it cannot tell a loose garment from a tight
            // one, which is the only distinction that matters here.
            if (!string.IsNullOrEmpty(itemName) && ItemsHidingTorso.Contains(itemName))
                return new[] { "Torso" };

            return new string[0];
        }

        /// <summary>
        ///     The gameplay <see cref="EquipmentSlot" /> a wardrobe slot corresponds to, for setting an
        ///     item's forced equip slot. Reverse of <see cref="UmaWardrobeSlotMap.MapForClothingAuthoring" />.
        ///     <para>
        ///     NO MAPPING IS <c>null</c>, NOT <c>default(EquipmentSlot)</c>. <see cref="EquipmentSlot.PrimaryWeapon" />
        ///     is 0, so the default a failed lookup leaves behind is the primary-weapon hand - an arbitrary
        ///     slot, not a neutral value. The enum has no <c>None</c> and cannot gain one (its values are
        ///     persisted in equipment saves), so "no single slot" has to be no value at all.
        ///     </para>
        ///     <para>
        ///     <c>null</c> ALSO MEANS AMBIGUOUS, which is why this is not a plain inverse. The mapping is
        ///     many-to-one for <c>"Hands"</c>: <see cref="UmaWardrobeSlotMap.MapForClothingAuthoring" />
        ///     returns it for BOTH <see cref="EquipmentSlot.LeftHand" /> and <see cref="EquipmentSlot.RightHand" />
        ///     (two distinct values, 0 and 1), so taking the first match made every glove resolve to
        ///     <c>PrimaryWeapon</c>. A forced slot is rewritten by <c>EquipmentSystem.ResolveRequestedSlot</c>,
        ///     so a right-hand glove request silently became a left-hand one. A glove is authored once in the
        ///     single "Hands" wardrobe slot and that data does not say which hand, so the item is left
        ///     UNFORCED and either hand can equip it.
        ///     </para>
        /// </summary>
        public static EquipmentSlot? TryGetEquipmentSlot(string wardrobeSlot)
        {
            // The unmapped candidates map to string.Empty, so an empty name would otherwise match one:
            // that is how an empty category used to resolve to EquipmentSlot.LeftHip.
            if (string.IsNullOrEmpty(wardrobeSlot)) return null;

            EquipmentSlot? match = null;
            foreach (EquipmentSlot candidate in System.Enum.GetValues(typeof(EquipmentSlot)))
            {
                if (!string.Equals(UmaWardrobeSlotMap.MapForClothingAuthoring(candidate), wardrobeSlot,
                        System.StringComparison.Ordinal))
                    continue;

                // A SECOND, DIFFERENT EquipmentSlot mapping to the same wardrobe slot makes the inverse
                // ambiguous. Picking one of them is exactly the bug this replaced.
                if (match.HasValue && match.Value != candidate) return null;

                match = candidate;
            }

            return match;
        }

        // ------------------------------------------------------------------ weapon categories

        /// <summary>
        ///     Weapon folder categories. These are <c>WeaponCategory</c> names, NOT wardrobe slots: a weapon
        ///     carries no UMA assets at all. It attaches to a socket that <c>EquipmentSystem.Sockets</c>
        ///     resolves through the humanoid Avatar (or a named transform), and the hand slots are explicitly
        ///     excluded from <c>RebuildEquippedVisuals</c> because <c>WeaponSystem</c> owns them.
        /// </summary>
        public static IReadOnlyList<string> WeaponCategories => WeaponCategoryNames;

        private static readonly string[] WeaponCategoryNames =
            System.Enum.GetNames(typeof(Zombera.Combat.WeaponCategory));

        /// <summary>True when <paramref name="category" /> is a real <c>WeaponCategory</c> name.</summary>
        public static bool IsWeaponCategory(string category, out string reason)
        {
            if (string.IsNullOrWhiteSpace(category))
            {
                reason = "is empty.";
                return false;
            }

            for (var i = 0; i < WeaponCategoryNames.Length; i++)
            {
                if (string.Equals(WeaponCategoryNames[i], category, System.StringComparison.Ordinal))
                {
                    reason = "ok";
                    return true;
                }
            }

            reason = "is not a WeaponCategory. Known: " + string.Join(", ", WeaponCategoryNames) + ".";
            return false;
        }

        // ------------------------------------------------------------------ validation

        /// <summary>
        ///     Asserts that the declared wardrobe vocabulary and the mapping agree with what the playable
        ///     races actually serialize. Returns false with a line-per-problem report.
        /// </summary>
        public static bool Validate(out string report)
        {
            var problems = new List<string>();
            var races = new Dictionary<string, List<string>>();

            for (var i = 0; i < PlayableRaces.Length; i++)
            {
                var race = PlayableRaces[i];
                if (!RaceAssetPaths.TryGetValue(race, out var path))
                {
                    problems.Add("No race asset path declared for '" + race + "'.");
                    continue;
                }

                var raceData = AssetDatabase.LoadAssetAtPath<RaceData>(path);
                if (raceData == null)
                {
                    problems.Add("Race asset not found: " + path);
                    continue;
                }

                races[race] = raceData.wardrobeSlots ?? new List<string>();
                if (races[race].Count == 0)
                    problems.Add("Race '" + race + "' serializes an EMPTY wardrobeSlots list.");
            }

            CheckDeclaredVocabularyMatchesRaces(races, problems);
            CheckMappingTargetsExist(races, problems);

            var builder = new StringBuilder();
            for (var i = 0; i < problems.Count; i++)
                builder.AppendLine(" - " + problems[i]);

            report = problems.Count == 0
                ? "OK: " + races.Count + " race(s) checked; every mapped wardrobe slot exists on all of them."
                : problems.Count + " problem(s):\n" + builder.ToString().TrimEnd();

            return problems.Count == 0;
        }

        /// <summary>
        ///     The declared list is a convenience for tooling; the race assets are the authority. If a race
        ///     edit adds or renames a slot, this is what notices.
        /// </summary>
        private static void CheckDeclaredVocabularyMatchesRaces(
            Dictionary<string, List<string>> races,
            List<string> problems)
        {
            var declared = new HashSet<string>(UmaWardrobeSlotMap.KnownWardrobeSlots);

            foreach (var pair in races)
            {
                var actual = new HashSet<string>(pair.Value);

                foreach (var slot in actual)
                {
                    if (!declared.Contains(slot))
                        problems.Add("Race '" + pair.Key + "' has wardrobe slot '" + slot +
                                     "' which UmaWardrobeSlotMap.KnownWardrobeSlots does not declare.");
                }

                foreach (var slot in declared)
                {
                    if (!actual.Contains(slot))
                        problems.Add("UmaWardrobeSlotMap declares wardrobe slot '" + slot +
                                     "' which race '" + pair.Key + "' does not have.");
                }
            }
        }

        /// <summary>
        ///     The check that would have caught Belt -> "Belt". Every equipment slot that maps to a wardrobe
        ///     slot must map to one that exists on EVERY playable race - a recipe in a slot one race lacks
        ///     silently never equips on that race.
        /// </summary>
        private static void CheckMappingTargetsExist(
            Dictionary<string, List<string>> races,
            List<string> problems)
        {
            foreach (EquipmentSlot slot in System.Enum.GetValues(typeof(EquipmentSlot)))
            {
                CheckOneTarget(slot, UmaWardrobeSlotMap.MapForEquipmentSync(slot), "equipment sync", races, problems);
                CheckOneTarget(slot, UmaWardrobeSlotMap.MapForClothingAuthoring(slot), "clothing authoring",
                    races, problems);
            }
        }

        private static void CheckOneTarget(
            EquipmentSlot slot,
            string target,
            string purpose,
            Dictionary<string, List<string>> races,
            List<string> problems)
        {
            // Empty is meaningful for the equipment-sync map: hand slots are owned by WeaponSystem, and
            // ClearMappedUmaSlots would otherwise wipe a glove-layer recipe on every sync.
            if (string.IsNullOrEmpty(target))
                return;

            if (!IsWardrobeSlotOnAllRaces(target, out var reason))
                problems.Add("EquipmentSlot." + slot + " -> '" + target + "' (" + purpose + ") " + reason);
        }

        /// <summary>
        ///     True when <paramref name="target" /> is a usable wardrobe slot on EVERY playable race.
        ///     <para>
        ///     Public because it is the regression test for the mapping. The shipped mapping had
        ///     <c>EquipmentSlot.Belt -> "Belt"</c>, which this returns false for with the reason
        ///     "does not exist on race 'HumanMale'", and the fix - <c>"Waist"</c> - returns true. A check
        ///     that cannot fail proves nothing, so this is deliberately callable for a single mapping
        ///     rather than only in aggregate. The pipeline stages use it on each mapping they create.
        ///     </para>
        /// </summary>
        public static bool IsWardrobeSlotOnAllRaces(string target, out string reason)
        {
            if (!UmaWardrobeSlotMap.IsUsableWardrobeSlot(target))
            {
                reason = "is not a usable wardrobe slot (unknown to the vocabulary, or UMA's 'None').";
                return false;
            }

            var compared = 0;
            for (var i = 0; i < PlayableRaces.Length; i++)
            {
                var raceData = LoadRaceData(PlayableRaces[i]);
                // Skipping an unloadable race answered "ok" for ANY slot after comparing nothing, which is the
                // one input this check exists to reject. Validate treats the same missing asset as a problem,
                // so a skip here let the two halves of one registry disagree.
                if (raceData == null || raceData.wardrobeSlots == null)
                {
                    reason = "could not be verified: race '" + PlayableRaces[i] + "' could not be loaded.";
                    return false;
                }

                compared++;

                if (!raceData.wardrobeSlots.Contains(target))
                {
                    reason = "does not exist on race '" + PlayableRaces[i] + "'.";
                    return false;
                }
            }

            if (compared == 0)
            {
                reason = "could not be verified: no playable race was compared.";
                return false;
            }

            reason = "ok";
            return true;
        }

        // ------------------------------------------------------------------ menu

        /// <summary>
        ///     MCP/console entry point. <c>Validate</c> takes an <c>out</c> parameter, which the reflector
        ///     cannot serialize, so this exposes the same result as a plain string.
        /// </summary>
        public static string ValidateReport()
        {
            return Validate(out var report) ? "PASS - " + report : "FAIL - " + report;
        }

        /// <summary>
        ///     MCP/console probe for one slot name. Exists so the regression can be demonstrated rather
        ///     than asserted: <c>ProbeWardrobeSlot("Belt")</c> must report invalid and
        ///     <c>ProbeWardrobeSlot("Waist")</c> valid.
        /// </summary>
        public static string ProbeWardrobeSlot(string target)
        {
            return IsWardrobeSlotOnAllRaces(target, out var reason)
                ? "VALID   '" + target + "'"
                : "INVALID '" + target + "' - " + reason;
        }

        [MenuItem("Zombera/Content/Validate Wardrobe Slot Mapping", priority = 1101)]
        private static void MenuValidate()
        {
            var ok = Validate(out var report);
            if (ok)
                Debug.Log("[UmaContentPipelineRegistry] " + report);
            else
                Debug.LogError("[UmaContentPipelineRegistry] " + report);
        }
    }
}
#endif
