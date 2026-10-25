#if UNITY_EDITOR
// UmaWeaponRepair.Plan.cs
// Worklist, plan data model and the CATEGORY TUNING TABLE for the weapon repair tool.
//
// The worklist is deliberately a DECLARATION rather than a discovery. Every one of the nine broken
// weapons has an ItemDefinition in a different legacy tree (a flat folder for 50_Cal, a Meshy_AI__*
// import folder for six of them, a --shared tree for the other two), and a discovery pass that got
// one of them wrong would MOVE THE WRONG ASSET - which is exactly the failure this tool exists to
// clean up after. Declared paths are checkable; inferred ones are not.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>What a planned action does when applied. The value doubles as the apply priority.</summary>
    public enum WeaponRepairActionKind
    {
        /// <summary>The <c>ItemDefinition</c> itself, relocated from wherever it lives today.</summary>
        MoveItemDefinition = 0,

        /// <summary>The pre-existing <c>WeaponData</c> relocated into the item's <c>Data/</c>.</summary>
        MoveWeaponData = 1,

        /// <summary>A new <c>WeaponData</c> is created because the reference is null or dangling.</summary>
        CreateWeaponData = 2,

        /// <summary>
        ///     Definitional fields are rewritten on a <c>WeaponData</c> that already exists and is only being
        ///     MOVED. Nothing changes path here - <c>Destination</c> carries the moved asset's new home purely
        ///     as its subject - so its ordering relative to the move is irrelevant.
        /// </summary>
        StampWeaponData = 3,

        /// <summary>
        ///     An icon the item ALREADY has, stranded in the legacy
        ///     <c>Assets/02_Shared/Art/InventoryIcons/Generated/</c> tree, relocated into <c>Icons/</c> with
        ///     its GUID intact. Preferred over rendering a new one: the sprite is already the item's, and
        ///     moving it keeps every existing reference to it resolving.
        /// </summary>
        MoveExistingIcon = 4,

        /// <summary>An fbx / material / texture / wrapper-prefab sorted into its canonical subfolder.</summary>
        SortFile = 5
    }

    /// <summary>One planned file operation. Nothing here has happened yet.</summary>
    public sealed class WeaponRepairAction
    {
        public WeaponRepairActionKind Kind;
        public string Source;
        public string Destination;
        public string Reason;

        public static WeaponRepairAction Move(
            WeaponRepairActionKind kind,
            string source,
            string destination,
            string reason) =>
            new() { Kind = kind, Source = source, Destination = destination, Reason = reason };
    }

    /// <summary>A file that is inside the item's flat folder but will NOT be moved, and why.</summary>
    public sealed class WeaponRepairLeftBehind
    {
        public string Path;
        public string Note;

        public static WeaponRepairLeftBehind Because(string path, string note) =>
            new() { Path = path, Note = note };
    }

    /// <summary>An immutable declaration of one broken weapon.</summary>
    public sealed class WeaponRepairEntry
    {
        public string ItemName;

        /// <summary>A <c>WeaponCategory</c> name: Pistol, Rifle, Shotgun, Melee, Throwable or Bow.</summary>
        public string Category;

        /// <summary>Where the <c>ItemDefinition</c> lives today. Absolute project-relative asset path.</summary>
        public string ItemDefinitionPath;

        /// <summary>
        ///     A pre-existing <c>WeaponData</c> to MOVE instead of creating one, or null to create.
        ///     Only <c>50_Cal</c> has one: its reference already resolves, so recreating it would throw
        ///     away the tuning and change the GUID that the <c>ItemDefinition</c> points at.
        /// </summary>
        public string ExistingWeaponDataPath;

        /// <summary>
        ///     A SECOND <c>ItemDefinition</c> for the same item, verified to be a dead orphan. Reported as an
        ///     unreferenced duplicate and never repaired, moved or deleted - resolving a duplicate is a
        ///     content decision about which asset is canonical and what points at the other, and that is
        ///     precisely the decision that destroyed 50_Cal_Wrapper.asset last time it was made by a tool.
        /// </summary>
        public string DuplicateItemDefinitionPath;

        /// <summary>Why the duplicate is considered dead. Quoted verbatim in the report.</summary>
        public string DuplicateReason;

        /// <summary>
        ///     A shared asset this item points at that ALSO belongs to a different item, so the move must
        ///     happen exactly once. <c>50_Cal/50_Cal_Wrapper.prefab</c> is the live case: both
        ///     <c>50_Cal</c> (itemId weapon_50_cal) and the orphan <c>50_Cal_Wrapper</c> (itemId
        ///     weapon_50_cal_wrapper) point at guid ab32b0601d5089a49b8a38424a17fad6.
        /// </summary>
        public string SharedMoveNote;
    }

    /// <summary>Everything the reporter and the repair job need to agree on for one item.</summary>
    public sealed class WeaponRepairPlan
    {
        public WeaponRepairEntry Entry;
        public int CategoryValue = -1;
        public string Category = string.Empty;

        public string TargetRoot = string.Empty;
        public string TargetItemDefinitionPath = string.Empty;
        public string TargetWeaponDataPath = string.Empty;
        public string TargetIconPath = string.Empty;

        public string ResolvedItemDefinitionPath;
        public string ResolvedItemId = "(unknown)";
        public string ResolvedDisplayName = "(unknown)";

        public bool AlreadyRepaired;
        public bool WeaponDataReferenceIsNull;
        public bool WeaponDataReferenceIsDangling;
        public string ResolvedWeaponDataPath;

        /// <summary>Non-null when the item cannot be repaired at all; the reason, one line.</summary>
        public string Blocked;

        public readonly List<WeaponRepairAction> Actions = new();
        public readonly List<string> Collisions = new();
        public readonly List<WeaponRepairLeftBehind> LeftBehind = new();
        public readonly List<WeaponRepairLeftBehind> Duplicates = new();

        public string FlatFolder = string.Empty;

        /// <summary>True when the declared ItemDefinition path no longer resolves but the target does.</summary>
        public bool RepairedByTargetRoot => AlreadyRepaired && ResolvedItemDefinitionPath != null &&
                                            string.Equals(ResolvedItemDefinitionPath, TargetItemDefinitionPath,
                                                System.StringComparison.OrdinalIgnoreCase);

        public bool BlockerPresent => !string.IsNullOrEmpty(Blocked);

        public void Block(string reason)
        {
            if (string.IsNullOrEmpty(Blocked))
                Blocked = reason;
        }
    }

    public static partial class UmaWeaponRepair
    {
        /// <summary>Weapons root. Delegates to <c>UmaContentPipelineRegistry.WeaponsRoot</c>.</summary>
        public const string WeaponsRoot = UmaContentPipelineRegistry.WeaponsRoot;

        /// <summary>Where the tool appends its run log.</summary>
        public const string ReportRelativePath = "artifacts/uma-content/last-weapon-repair.txt";

        /// <summary>
        ///     The nine broken weapons. Verified by a filesystem audit: these are the exact locations of the
        ///     <c>ItemDefinition</c> assets TODAY, not where they should end up.
        /// </summary>
        public static readonly WeaponRepairEntry[] Worklist =
        {
            new()
            {
                ItemName = "50_Cal",
                Category = "Rifle",
                ItemDefinitionPath = WeaponsRoot + "/50_Cal/50_Cal.asset",
                // The only one of the nine whose equippedWeaponData already resolves. MOVE it.
                ExistingWeaponDataPath = "Assets/02_Shared/ScriptableObjects/Weapons/50_Cal.asset",
                DuplicateItemDefinitionPath = "Assets/02_Shared/ScriptableObjects/Items/50_Cal/50_Cal_Wrapper.asset",
                DuplicateReason =
                    "itemId weapon_50_cal_wrapper; its equippedVisualPrefab is the SAME prefab as 50_Cal's " +
                    "(guid ab32b0601d5089a49b8a38424a17fad6) and its equippedWeaponData " +
                    "(guid 9084f54820c355f42a64dba5f993b646) does not exist anywhere in the project.",
                SharedMoveNote =
                    "50_Cal_Wrapper.prefab is pointed at by BOTH 50_Cal.asset and the 50_Cal_Wrapper.asset " +
                    "duplicate. It is moved exactly ONCE (-> Wrappers/) and the GUID is preserved, so both " +
                    "references survive; it is never treated as debris."
            },
            new()
            {
                ItemName = "CrossBow",
                Category = "Bow",
                ItemDefinitionPath = GunsRoot("Meshy_AI__0524093907_texture")
            },
            new()
            {
                ItemName = "Glock",
                Category = "Pistol",
                ItemDefinitionPath = GunsRoot("Meshy_AI__0524081057_texture")
            },
            new()
            {
                ItemName = "LMG",
                Category = "Rifle",
                ItemDefinitionPath = GunsRoot("Meshy_AI__0524082115_texture")
            },
            new()
            {
                ItemName = "M14",
                Category = "Rifle",
                ItemDefinitionPath = GunsRoot("Meshy_AI__0524082630_texture")
            },
            new()
            {
                ItemName = "Revolver",
                Category = "Pistol",
                ItemDefinitionPath = GunsRoot("Meshy_AI__0524093540_texture")
            },
            new()
            {
                ItemName = "Rocket_Propelled_Rifl",
                Category = "Rifle",
                ItemDefinitionPath = "Assets/02_Shared/ScriptableObjects/Items/Guns/Rocket_Propelled_Rifl/" +
                                     "Rocket_Propelled_Rifl.asset",
                DuplicateItemDefinitionPath = WeaponsRoot + "/Rocket_Propelled_Rifl.asset",
                DuplicateReason =
                    "itemId weapon_guns_rocket_propelled_rifl_rocket_propelled_rifl (path-derived); its " +
                    "equippedVisualPrefab (guid 150193d6ce7fbc04ca5eca47fb113798) and its equippedWeaponData " +
                    "(guid 8dce3056989fc674fa11d1d4a2b0485e) both resolve to NOTHING. It is a dead orphan. " +
                    "NOTE it is a SIBLING of the flat folder " + WeaponsRoot + "/Rocket_Propelled_Rifl/, not " +
                    "inside it, so the file sort never sees it."
            },
            new()
            {
                ItemName = "Shotgun",
                Category = "Shotgun",
                ItemDefinitionPath = GunsRoot("Meshy_AI__0524082050_texture")
            },
            new()
            {
                ItemName = "Uzi",
                Category = "Pistol",
                ItemDefinitionPath = GunsRoot("Meshy_AI__0524082646_texture")
            }
        };

        private static string GunsRoot(string folderName) =>
            "Assets/02_Shared/ScriptableObjects/Items/Guns/" + folderName + "/" + folderName + ".asset";

        // ==================================================================================
        // PLACEHOLDER WEAPON TUNING - THIS TABLE IS THE ONE THING TO TUNE.
        //
        // These are NOT balance numbers taken from a design document. Eight of the nine weapons have
        // no WeaponData at all (their equippedWeaponData GUID is dangling), so without these values
        // WeaponSystem would receive a null and the weapon would fire nothing. They are authored to be
        // PLAUSIBLE SIBLINGS of the three weapon stats that actually ship, whose values are quoted
        // beside each row so a reader can see the shape they were derived from:
        //
        //   Katana      (Melee,      shipped)  dmg 18  range  2  fire 1.4  mag 1  recoil 0.00  spread 0.0  reload 0.0
        //   50_Cal      (Rifle,      shipped)  dmg 24  range 65  fire 8.2  mag 30 recoil 0.55  spread 2.5  reload 2.2
        //   Weapon_Bow  (Bow,        shipped)  dmg 12  range 25  fire 1.0  mag 1  recoil 0.30  spread 1.5  reload 0.9
        //
        // Pistol, Shotgun and Throwable have NO shipped example. Pistol reuses the shipped fireRate 1.4
        // (Katana's) rather than inventing a number, and Shotgun likewise reuses 1.0; everything else in
        // those rows is a deliberate placeholder. Throwable is never reached by this worklist - it is
        // present only so the table is total over WeaponCategory.
        //
        // Keyed by the WeaponCategory INT VALUE (Pistol=0, Rifle=1, Shotgun=2, Melee=3, Throwable=4,
        // Bow=5). TuningTableSelfCheck() fails loudly if that enum ever moves, and the rows cannot be read
        // until that check passes.
        // ==================================================================================

        /// <summary>
        ///     The columns of <see cref="CategoryTuning" />, in order - the ONE ordered table: these names are both
        ///     the serialized fields <c>ApplyBalanceTable</c> writes and the labels it prints, so a column cannot be
        ///     renamed or moved on one side only.
        /// </summary>
        private static readonly string[] TuningColumns =
        {
            "baseDamage", "effectiveRange", "fireRate", "magazineSize",
            "recoilForce", "spreadAngle", "reloadTimeSeconds"
        };

        /// <summary>
        ///     The <c>WeaponCategory</c> names the rows below were written for, in row order. The rows are
        ///     keyed by the enum's INT VALUE, so a reorder keeps the row count identical - it is a NAME
        ///     comparison, not a count, that can detect the failure the banner warns about.
        /// </summary>
        private static readonly string[] TuningRowOrder =
        {
            "Pistol", "Rifle", "Shotgun", "Melee", "Throwable", "Bow"
        };

        /// <summary>
        ///     PLACEHOLDER tuning, one row per <c>WeaponCategory</c> int. See the banner above before
        ///     changing a number here - and prefer tuning the created assets in the Inspector if the value
        ///     is a one-off, because this table applies to every weapon of that category that this tool
        ///     creates.
        ///     <para>
        ///     Never read directly: read through <see cref="CategoryTuning" />, which refuses a table that
        ///     FAILS <see cref="TuningTableSelfCheck" />.
        ///     </para>
        /// </summary>
        private static readonly float[][] CategoryTuningRows =
        {
            /* 0 Pistol    */ new[] { 14f, 30f, 1.4f, 12f, 0.28f, 1.8f, 1.4f },
            /* 1 Rifle     */ new[] { 24f, 65f, 8.2f, 30f, 0.55f, 2.5f, 2.2f },
            /* 2 Shotgun   */ new[] { 40f, 18f, 1.0f, 6f, 1.10f, 7.0f, 3.0f },
            /* 3 Melee     */ new[] { 18f, 2f, 1.4f, 1f, 0f, 0f, 0f },
            /* 4 Throwable */ new[] { 60f, 25f, 0.7f, 1f, 0.20f, 3.0f, 0.8f },
            /* 5 Bow       */ new[] { 12f, 25f, 1.0f, 1f, 0.30f, 1.5f, 0.9f }
        };

        /// <summary>
        ///     The table, FAIL-CLOSED: a table that no longer lines up with <c>WeaponCategory</c> throws the
        ///     self-check's FAIL reason instead of handing back a row. This is what makes the check's verdict
        ///     affect the run rather than only the report - the misaligned row is never written, the item
        ///     fails with that reason, and the job returns a failure. Applying it anyway would put another
        ///     category's numbers on the weapon, or throw an <c>IndexOutOfRangeException</c> halfway through
        ///     the write.
        /// </summary>
        private static float[][] CategoryTuning
        {
            get
            {
                var failure = TuningTableFailure();
                if (failure != null)
                    throw new System.InvalidOperationException(failure);

                return CategoryTuningRows;
            }
        }

        /// <summary>
        ///     A self-check on the table, exposed as a string so it is callable over MCP. Fails when the
        ///     table is not total over <c>WeaponCategory</c>, a row is the wrong width, or the enum has been
        ///     reordered out from under the rows' documented order - a silent misalignment here would write
        ///     Bow numbers onto a Shotgun.
        /// </summary>
        public static string TuningTableSelfCheck()
        {
            var failure = TuningTableFailure();
            if (failure != null)
                return failure;

            var names = System.Enum.GetNames(typeof(Zombera.Combat.WeaponCategory));
            return "PASS: " + names.Length + " category row(s) x " + TuningColumns.Length +
                   " column(s), aligned with WeaponCategory (" + string.Join(", ", names) + ").";
        }

        /// <summary>The self-check's FAIL text, or null when the table may be applied.</summary>
        private static string TuningTableFailure()
        {
            var names = System.Enum.GetNames(typeof(Zombera.Combat.WeaponCategory));

            if (CategoryTuningRows.Length != names.Length)
            {
                return "FAIL: CategoryTuning has " + CategoryTuningRows.Length +
                       " row(s) but WeaponCategory has " + names.Length +
                       " value(s). Every category needs exactly one row.";
            }

            if (TuningRowOrder.Length != names.Length)
            {
                return "FAIL: TuningRowOrder names " + TuningRowOrder.Length + " row(s) but WeaponCategory " +
                       "has " + names.Length + " value(s).";
            }

            for (var i = 0; i < names.Length; i++)
            {
                if (!string.Equals(names[i], TuningRowOrder[i], System.StringComparison.Ordinal))
                {
                    return "FAIL: WeaponCategory[" + i + "] is '" + names[i] + "' but CategoryTuning row " + i +
                           " holds '" + TuningRowOrder[i] + "' numbers. The rows are keyed by the enum's int " +
                           "value, so a reorder hands every category another category's tuning.";
                }
            }

            for (var i = 0; i < CategoryTuningRows.Length; i++)
            {
                if (CategoryTuningRows[i].Length != TuningColumns.Length)
                {
                    return "FAIL: row " + i + " (" + names[i] + ") has " + CategoryTuningRows[i].Length +
                           " value(s); expected " + TuningColumns.Length + " (" +
                           string.Join(", ", TuningColumns) + ").";
                }
            }

            return null;
        }

        /// <summary>Prints the whole placeholder table as text, for pasting into a review.</summary>
        public static string TuningTableReport()
        {
            var names = System.Enum.GetNames(typeof(Zombera.Combat.WeaponCategory));
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("PLACEHOLDER weapon tuning - not balance data; see CategoryTuning's banner.");
            builder.AppendLine(string.Join(" | ", TuningColumns));

            // The RAW rows are printed even when the self-check FAILS, so the mismatch can be diagnosed
            // instead of the report throwing on the same gate the run would.
            for (var i = 0; i < CategoryTuningRows.Length; i++)
            {
                var name = i < names.Length ? names[i] : "(no category)";
                builder.AppendLine("[" + i + "] " + name + " | " +
                                   string.Join(" | ", System.Array.ConvertAll(
                                       CategoryTuningRows[i],
                                       v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            }

            return builder.ToString();
        }
    }
}
#endif
