// Resolves the worktree root and the shipped-data / output paths. Never copies the shipped JSON.
using System;
using System.IO;

namespace Zombera.OfflineCrafting.Lab
{
    public static class LabPaths
    {
        public static string RepoRoot { get; private set; }

        public static string DataDir
        {
            get { return Path.Combine(RepoRoot, "Assets", "01_Game", "06_Inventory", "Crafting", "Data"); }
        }

        // The shipped catalogs are Resources TextAssets; blocked recipes stay out of Resources.
        public static string ResourceDataDir
        {
            get { return Path.Combine(RepoRoot, "Assets", "Resources", "Zombera", "Crafting"); }
        }

        public static string RecipesJson
        {
            get { return Path.Combine(ResourceDataDir, "recipes.json"); }
        }

        public static string BlockedRecipesJson
        {
            get { return Path.Combine(DataDir, "recipes.blocked.json"); }
        }

        public static string SalvageJson
        {
            get { return Path.Combine(ResourceDataDir, "salvage.json"); }
        }

        public static string ItemTagsJson
        {
            get { return Path.Combine(RepoRoot, "tools", "offline-crafting", "data", "item-tags.proposed.json"); }
        }

        public static string OutputDir
        {
            get { return Path.Combine(RepoRoot, "artifacts", "crafting", "lab"); }
        }

        // --- Item assets (M1) -------------------------------------------------------------

        // Live main HEAD with Money's 20x prices: 2c5d14904 (was ada8f54e8 when the C3 slot kit was prepared).
        public const string Snapshot = "2c5d14904";

        // M1/M1b item tables were authored against this older live snapshot; only the data
        // validation in CraftingItemCatalog still needs it.
        public const string ItemDataSnapshot = "462802f38";

        // Inventory's committed item model: the field union is read from this commit, never the
        // inventory worktree's working file.
        public const string InventoryCommit = "8cf1cb6ca"; // I3+I4 as landed in live (same ItemDefinition.cs as 5987b7434)
        public const string InventoryItemDefinitionRelativePath =
            "Assets/01_Game/06_Inventory/Items/ItemDefinition.cs";

        // --- Batched item slot (M3): Money's read-only snapshot, configured in ONE place -----
        // Commit 807f2e35b: Money's 22 consumable/valuable ItemDefinitions (its E5 slot).
        public const string MoneySnapshot = "807f2e35b";
        public const string MoneyWorktreeName = "money-trade-684a83";
        public const string MoneyItemRoot = "Assets/02_Shared/ScriptableObjects/Items/Consumables";

        public static string MoneyWorktree
        {
            get
            {
                var local = Path.GetFullPath(Path.Combine(RepoRoot, "..", MoneyWorktreeName));
                if (Directory.Exists(local))
                {
                    return local;
                }

                var fromEnv = Environment.GetEnvironmentVariable("ZOMBERA_MONEY_WORKTREE");
                return string.IsNullOrEmpty(fromEnv) ? local : Path.GetFullPath(fromEnv);
            }
        }

        public static string MaterialItemsJson
        {
            get { return Path.Combine(RepoRoot, "tools", "offline-crafting", "data", "material-items.json"); }
        }

        public static string ToolItemsJson
        {
            get { return Path.Combine(RepoRoot, "tools", "offline-crafting", "data", "tool-items.json"); }
        }

        public static string ItemsOutputDir
        {
            get { return Path.Combine(RepoRoot, "artifacts", "crafting", "items"); }
        }

        /// <summary>Money's trade values: prefer the lab's 20x copy, then the old read-only worktree.</summary>
        public static string MoneyValuesPath
        {
            get
            {
                var local = Path.GetFullPath(Path.Combine(
                    RepoRoot, "tools", "money", "item-values.json"));
                if (File.Exists(local))
                {
                    return local;
                }

                return Path.GetFullPath(Path.Combine(
                    RepoRoot, "..", "money-trade-684a83", "tools", "money", "item-values.json"));
            }
        }

        public static void Initialize()
        {
            var root = FindRoot(AppContext.BaseDirectory) ?? FindRoot(Directory.GetCurrentDirectory());
            if (root == null)
            {
                throw new InvalidOperationException(
                    "Could not find the worktree root (expected Assets/Resources/Zombera/Crafting/recipes.json above the lab binary or the current directory).");
            }

            RepoRoot = root;
            Directory.CreateDirectory(OutputDir);
        }

        public static string Output(string fileName)
        {
            return Path.Combine(OutputDir, fileName);
        }

        private static string FindRoot(string start)
        {
            if (string.IsNullOrEmpty(start))
            {
                return null;
            }

            var directory = new DirectoryInfo(Path.GetFullPath(start));
            while (directory != null)
            {
                var candidate = Path.Combine(
                    directory.FullName, "Assets", "Resources", "Zombera", "Crafting", "recipes.json");
                if (File.Exists(candidate))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return null;
        }
    }
}
