// Shipped data loading for body tuning, food values and crop definitions.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.OfflineFarming.Lab
{
    internal sealed class LabData
    {
        private const string DataRelativePath = "Assets/01_Game/06_Inventory/Data/Resources/Farming";

        public string RepoRoot;
        public BodyTuning Tuning;
        public FoodTable Foods;
        public CropCatalog Crops;

        public static LabData Load()
        {
            var root = FindRoot();
            var folder = Path.Combine(root, DataRelativePath.Replace('/', Path.DirectorySeparatorChar));
            var errors = new List<string>();
            var data = new LabData
            {
                RepoRoot = root,
                Tuning = BodyTuning.Parse(File.ReadAllText(Path.Combine(folder, "body.json")), errors),
                Foods = FoodTable.Parse(File.ReadAllText(Path.Combine(folder, "foods.json")), errors),
                Crops = CropCatalog.Parse(File.ReadAllText(Path.Combine(folder, "crops.json")), errors)
            };

            if (errors.Count > 0)
            {
                throw new InvalidOperationException("Data errors: " + string.Join("; ", errors));
            }

            return data;
        }

        private static string FindRoot()
        {
            var starts = new[]
            {
                AppContext.BaseDirectory,
                Directory.GetCurrentDirectory()
            };

            for (var i = 0; i < starts.Length; i++)
            {
                var root = WalkUp(starts[i]);
                if (root != null)
                {
                    return root;
                }
            }

            throw new InvalidOperationException("Could not find the worktree root containing " + DataRelativePath);
        }

        private static string WalkUp(string start)
        {
            if (string.IsNullOrEmpty(start))
            {
                return null;
            }

            DirectoryInfo directory;
            try
            {
                directory = new DirectoryInfo(Path.GetFullPath(start));
            }
            catch (ArgumentException)
            {
                return null;
            }

            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "Assets", "01_Game", "00_Framework", "Core", "Farming", "FarmField.cs");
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
