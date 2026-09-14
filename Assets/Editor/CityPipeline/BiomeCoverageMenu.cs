// BiomeCoverageMenu.cs
// Manual entry points for the biome coverage report.

using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    internal static class BiomeCoverageMenu
    {
        private const string Root = "Tools/Zombera/Biome Coverage/";

        [MenuItem(Root + "Analyze Live Biome Field", priority = 1)]
        private static void Analyze()
        {
            Debug.Log("[BiomeCoverage] " + BiomeCoverageReport.Run());
        }

        [MenuItem(Root + "Open Reports Folder", priority = 40)]
        private static void OpenFolder()
        {
            System.IO.Directory.CreateDirectory(BiomeCoverageReport.RootDir);
            EditorUtility.RevealInFinder(BiomeCoverageReport.RootDir);
        }
    }
}
