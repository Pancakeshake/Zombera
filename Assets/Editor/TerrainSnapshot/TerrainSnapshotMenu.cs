// TerrainSnapshotMenu.cs
// Manual entry points for terrain paint snapshots: capture, diff, restore, inventory.

using System;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.TerrainSnapshot
{
    internal static class TerrainSnapshotMenu
    {
        private const string Root = "Tools/Zombera/Terrain Snapshot/";

        [MenuItem(Root + "Capture Baseline (all terrains)", priority = 1)]
        private static void CaptureBaseline()
        {
            Debug.Log("[TerrainSnapshot] " + TerrainSnapshotCapture.CaptureAll(TerrainSnapshotCapture.BaselineLabel));
        }

        [MenuItem(Root + "Capture Timestamped Snapshot", priority = 2)]
        private static void CaptureTimestamped()
        {
            var label = "snap-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            Debug.Log("[TerrainSnapshot] " + TerrainSnapshotCapture.CaptureAll(label));
        }

        [MenuItem(Root + "Diff Baseline vs Newest Snapshot", priority = 20)]
        private static void DiffNewest()
        {
            var newest = TerrainSnapshotCapture.FindNewestLabel(TerrainSnapshotCapture.BaselineLabel);
            if (newest == null)
            {
                Debug.LogWarning($"[TerrainSnapshot] no snapshot other than '{TerrainSnapshotCapture.BaselineLabel}' exists yet");
                return;
            }
            Debug.Log("[TerrainSnapshot] " + TerrainSnapshotDiff.Run(TerrainSnapshotCapture.BaselineLabel, newest));
        }

        [MenuItem(Root + "Inventory of Baseline", priority = 21)]
        private static void InventoryBaseline()
        {
            Debug.Log("[TerrainSnapshot] " + TerrainSnapshotInventory.Run(TerrainSnapshotCapture.BaselineLabel));
        }

        [MenuItem(Root + "Restore Baseline (alphamaps only)…", priority = 40)]
        private static void RestoreAlphamaps()
        {
            if (!Confirm("alphamaps only (heights untouched)"))
                return;
            Debug.Log("[TerrainSnapshot] " + TerrainSnapshotRestore.Run(TerrainSnapshotCapture.BaselineLabel, true, false));
        }

        [MenuItem(Root + "Restore Baseline (alphamaps + heights)…", priority = 41)]
        private static void RestoreAll()
        {
            if (!Confirm("alphamaps AND heightmaps"))
                return;
            Debug.Log("[TerrainSnapshot] " + TerrainSnapshotRestore.Run(TerrainSnapshotCapture.BaselineLabel, true, true));
        }

        [MenuItem(Root + "Open Snapshots Folder", priority = 60)]
        private static void OpenFolder()
        {
            TerrainSnapshotIO.EnsureDirectory(TerrainSnapshotIO.RootDir);
            EditorUtility.RevealInFinder(TerrainSnapshotIO.RootDir);
        }

        private static bool Confirm(string what)
        {
            return EditorUtility.DisplayDialog(
                "Restore terrain paint",
                $"Overwrite {what} of every terrain in the active scene with the " +
                $"'{TerrainSnapshotCapture.BaselineLabel}' snapshot?\n\nEvery terrain in the grid is affected.",
                "Restore",
                "Cancel");
        }
    }
}
