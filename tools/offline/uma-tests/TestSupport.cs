// Shared helpers for the UMA-zombies offline harness: artifact paths only.
// The GrandPlan traffic/road fixtures and case ledger are not ported: no source under the
// compiled UMA-zombies folders depends on them.

using System;
using System.IO;

namespace Zombera.OfflineTests
{
    internal static class TestPaths
    {
        public static string ArtifactRoot
        {
            get
            {
                var overridden = System.Environment.GetEnvironmentVariable("ZOMBERA_OFFLINE_ARTIFACTS");
                if (!string.IsNullOrWhiteSpace(overridden)) return overridden;

                // tests\bin\<Configuration>\<tfm> -> tools\offline\artifacts
                var baseDir = AppContext.BaseDirectory;
                var toolsOffline = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", ".."));
                return Path.Combine(toolsOffline, "artifacts");
            }
        }

        public static string SvgDir => Path.Combine(ArtifactRoot, "svg");

        public static void EnsureDirs()
        {
            Directory.CreateDirectory(SvgDir);
        }
    }
}
