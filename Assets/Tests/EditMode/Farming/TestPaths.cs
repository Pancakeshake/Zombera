// Test-only path helper: walks up from the test binary to the worktree root to find shipped data files.
using System;
using System.IO;

namespace Zombera.Tests.EditMode.Farming
{
    internal static class TestPaths
    {
        private const string DataRelativePath = "Assets/01_Game/06_Inventory/Data/Resources/Farming";
        private const string CropsRelativePath = DataRelativePath + "/crops.json";
        private const string BodyRelativePath = DataRelativePath + "/body.json";
        private const string FoodsRelativePath = DataRelativePath + "/foods.json";
        private const string ButcheryRelativePath = DataRelativePath + "/butchery.json";
        private const string LivestockRelativePath = DataRelativePath + "/livestock.json";

        private static string _root;

        public static string CropsJsonPath
        {
            get { return Combine(CropsRelativePath); }
        }

        public static string BodyJsonPath
        {
            get { return Combine(BodyRelativePath); }
        }

        public static string FoodsJsonPath
        {
            get { return Combine(FoodsRelativePath); }
        }

        public static string ButcheryJsonPath
        {
            get { return Combine(ButcheryRelativePath); }
        }

        public static string LivestockJsonPath
        {
            get { return Combine(LivestockRelativePath); }
        }

        public static string WorktreeRoot
        {
            get
            {
                if (_root == null)
                {
                    _root = FindRoot();
                }

                return _root;
            }
        }

        private static string Combine(string relativePath)
        {
            return Path.Combine(WorktreeRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRoot()
        {
            var starts = new[]
            {
                AppContext.BaseDirectory,
                Directory.GetCurrentDirectory(),
                Path.GetDirectoryName(typeof(TestPaths).Assembly.Location)
            };

            for (var i = 0; i < starts.Length; i++)
            {
                var root = WalkUp(starts[i]);
                if (root != null)
                {
                    return root;
                }
            }

            throw new InvalidOperationException("Could not find the worktree root containing " + CropsRelativePath);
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
                var candidate = Path.Combine(directory.FullName, CropsRelativePath.Replace('/', Path.DirectorySeparatorChar));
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
