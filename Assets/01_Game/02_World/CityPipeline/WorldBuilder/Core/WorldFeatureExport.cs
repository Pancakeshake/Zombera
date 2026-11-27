using System;
using System.IO;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Opt-in per-seed feature JSON export for the offline map runner.</summary>
    public static class WorldFeatureExport
    {
        private const string DirectoryVariable = "ZOMBERA_FEATURE_EXPORT_DIR";
        private static bool _loggedError;

        public static bool Enabled
        {
            get { return !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable(DirectoryVariable)); }
        }

        public static void Write(string featureName, string json)
        {
            var directory = System.Environment.GetEnvironmentVariable(DirectoryVariable);
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, featureName + ".json"), json);
            }
            catch (Exception error)
            {
                if (_loggedError)
                {
                    return;
                }

                _loggedError = true;
                System.Console.Error.WriteLine("WorldFeatureExport: " + error.Message);
            }
        }
    }
}
