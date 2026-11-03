#if UNITY_EDITOR
// UmaBodyHidePaintBootstrap.cs
// One-time pre-landing bootstrap. Before this code lands, the user may already have painted
// MeshHideAssets, and those assets have no .written.json. The stage refuses such an asset rather than
// guessing; this entry copies the BASELINE bits from an offline mask directory into the missing record.
//
// It reads live asset bits, writes only <Item>_bodyhide.written.json, never touches an asset, and never
// calls SaveAssets. DryRun performs the same reads and logs but writes nothing.

using System;
using System.Collections.Generic;
using System.IO;
using UMA;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Entry point for the one-time paint-record bootstrap.</summary>
    public static class UmaBodyHidePaintBootstrap
    {
        /// <summary>Writes missing records. run_script entry: Zombera.Editor.UmaBodyHidePaintBootstrap.Run</summary>
        public static string Run(string baselineDir)
        {
            return Execute(baselineDir, false);
        }

        /// <summary>Reports only. run_script entry: Zombera.Editor.UmaBodyHidePaintBootstrap.DryRun</summary>
        public static string DryRun(string baselineDir)
        {
            return Execute(baselineDir, true);
        }

        private static string Execute(string baselineDir, bool dryRun)
        {
            if (string.IsNullOrWhiteSpace(baselineDir) || !Directory.Exists(baselineDir))
                return Fail("baseline directory not found: " + baselineDir);

            var liveByItem = IndexLiveAssets();
            var itemDirectories = Directory.GetDirectories(baselineDir);
            Array.Sort(itemDirectories, StringComparer.Ordinal);

            var items = 0;
            var lineCount = 0;
            var errors = 0;
            var records = 0;
            for (var i = 0; i < itemDirectories.Length; i++)
            {
                var result = ProcessItem(itemDirectories[i], liveByItem, dryRun);
                if (result == null)
                    continue;

                items++;
                lineCount += result.Lines;
                if (result.Error)
                    errors++;
                else if (result.RecordPresent)
                    records++;
            }

            return (dryRun ? "DryRun" : "Run") + " baseline=" + baselineDir + " items=" + items +
                   " lines=" + lineCount + " records=" + records + " errors=" + errors;
        }

        private static ItemBootstrapResult ProcessItem(
            string directory,
            Dictionary<string, List<LiveAsset>> liveByItem,
            bool dryRun)
        {
            var itemName = Path.GetFileName(directory);
            var baselinePath = Path.Combine(directory, itemName + "_bodyhide.json");
            if (!File.Exists(baselinePath))
            {
                Debug.Log("skip " + itemName + ": baseline mask not found");
                return null;
            }

            if (!liveByItem.TryGetValue(itemName, out var assets))
            {
                Debug.Log("skip " + itemName + ": no " + itemName + "_Hide_*.asset");
                return null;
            }

            var writtenPath = WrittenPath(itemName, assets[0].Path);
            if (writtenPath == null)
            {
                Debug.Log("skip " + itemName + ": no UMA_" + itemName + " asset folder");
                return null;
            }

            var absoluteWritten = ToAbsolute(writtenPath);
            var modelFolder = Path.GetDirectoryName(absoluteWritten);
            if (string.IsNullOrEmpty(modelFolder) || !Directory.Exists(modelFolder))
            {
                Debug.Log("skip " + itemName + ": Model folder not found: " + modelFolder);
                return null;
            }

            var lines = new List<string>();
            if (!UmaBodyHidePaint.TryBootstrapItem(
                    itemName,
                    baselinePath,
                    absoluteWritten,
                    ToLiveSlots(assets),
                    dryRun,
                    lines,
                    out var error))
            {
                Debug.LogError("bootstrap " + itemName + ": " + error);
                return new ItemBootstrapResult { Error = true };
            }

            for (var line = 0; line < lines.Count; line++)
                Debug.Log(lines[line]);
            return new ItemBootstrapResult
            {
                Lines = lines.Count,
                RecordPresent = File.Exists(absoluteWritten)
            };
        }

        private static Dictionary<string, List<LiveAsset>> IndexLiveAssets()
        {
            var map = new Dictionary<string, List<LiveAsset>>(StringComparer.Ordinal);
            var guids = AssetDatabase.FindAssets("t:MeshHideAsset");
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!TrySplitItemAndSlot(path, out var itemName, out var slotName))
                    continue;

                var asset = AssetDatabase.LoadAssetAtPath<MeshHideAsset>(path);
                if (asset == null)
                    continue;

                if (!map.TryGetValue(itemName, out var assets))
                {
                    assets = new List<LiveAsset>();
                    map.Add(itemName, assets);
                }

                assets.Add(new LiveAsset
                {
                    Path = path,
                    SlotName = slotName,
                    TriangleCount = asset.triangleFlags == null || asset.triangleFlags.Length == 0 ||
                                     asset.triangleFlags[0] == null
                        ? 0
                        : asset.triangleFlags[0].Length,
                    Bits = ReadBits(asset)
                });
            }

            foreach (var pair in map)
                pair.Value.Sort((left, right) => string.CompareOrdinal(left.SlotName, right.SlotName));
            return map;
        }

        private static bool TrySplitItemAndSlot(string assetPath, out string itemName, out string slotName)
        {
            itemName = null;
            slotName = null;
            var umaFolder = Parent(assetPath);
            var folderName = Name(umaFolder);
            if (!folderName.StartsWith("UMA_", StringComparison.Ordinal))
                return false;

            itemName = folderName.Substring(4);
            var file = Path.GetFileNameWithoutExtension(assetPath);
            var prefix = itemName + "_Hide_";
            if (itemName.Length == 0 || !file.StartsWith(prefix, StringComparison.Ordinal))
                return false;

            slotName = file.Substring(prefix.Length);
            return slotName.Length > 0;
        }

        private static string WrittenPath(string itemName, string assetPath)
        {
            var umaFolder = Parent(assetPath);
            if (!string.Equals(Name(umaFolder), "UMA_" + itemName, StringComparison.Ordinal))
                return null;
            var itemFolder = Parent(umaFolder);
            if (string.IsNullOrEmpty(itemFolder))
                return null;
            return itemFolder + "/Model/" + itemName + "_bodyhide.written.json";
        }

        private static List<UmaBodyHideBootstrapLiveSlot> ToLiveSlots(List<LiveAsset> assets)
        {
            var slots = new List<UmaBodyHideBootstrapLiveSlot>(assets.Count);
            for (var i = 0; i < assets.Count; i++)
            {
                slots.Add(new UmaBodyHideBootstrapLiveSlot(
                    assets[i].SlotName, assets[i].TriangleCount, assets[i].Bits));
            }

            return slots;
        }

        private static bool[] ReadBits(MeshHideAsset asset)
        {
            var flags = asset.triangleFlags;
            if (flags == null || flags.Length != 1 || flags[0] == null)
                return null;
            var bits = new bool[flags[0].Length];
            for (var i = 0; i < bits.Length; i++)
                bits[i] = flags[0][i];
            return bits;
        }

        private static string ToAbsolute(string assetPath)
        {
            var assets = Directory.GetParent(Application.dataPath);
            var root = assets == null ? Application.dataPath : assets.FullName;
            return Path.Combine(root, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string Parent(string path)
        {
            var slash = path == null ? -1 : path.LastIndexOf('/');
            return slash < 0 ? string.Empty : path.Substring(0, slash);
        }

        private static string Name(string path)
        {
            var slash = path == null ? -1 : path.LastIndexOf('/');
            return slash < 0 ? path ?? string.Empty : path.Substring(slash + 1);
        }

        private static string Fail(string message)
        {
            Debug.LogError(message);
            return "ERROR " + message;
        }

        private sealed class ItemBootstrapResult
        {
            public int Lines;
            public bool Error;
            public bool RecordPresent;
        }

        private sealed class LiveAsset
        {
            public string Path;
            public string SlotName;
            public int TriangleCount;
            public bool[] Bits;
        }
    }
}
#endif
