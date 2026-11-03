#if UNITY_EDITOR
// BakedBodyOutfitTableBuilder.cs
// Builds Resources/BakedBodyOutfitTable from every Crowd/*.profile.json sidecar: the wardrobe each baked
// civilian wears plus its captured appearance, so corpse loot and recruiting need no editor at runtime.
// One malformed sidecar is skipped with a single warning; the rest of the table is still written.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.AI;

namespace Zombera.Editor
{
    /// <summary>Editor-only builder for the runtime baked-body outfit table.</summary>
    public static class BakedBodyOutfitTableBuilder
    {
        /// <summary>Where the crowd bakes write their civilian profile sidecars.</summary>
        public const string CrowdFolder = UmaCivilianBaker.CrowdTargetFolder;

        /// <summary>The catalog's Resources folder; the runtime table sits beside it.</summary>
        public const string TableFolder = "Assets/01_Game/00_Framework/AI/Resources";

        public const string TablePath = TableFolder + "/" + BakedBodyOutfitTable.ResourcesName + ".asset";

        private const string SidecarSuffix = ".profile.json";

        [MenuItem("Zombera/Zombies/Rebuild Baked Body Outfit Table")]
        public static void RebuildFromMenu()
        {
            var entries = Rebuild();
            Debug.Log("[BakedBodyOutfitTableBuilder] menu rebuild wrote " + entries.Count + " entries.");
        }

        /// <summary>Rewrites <see cref="TablePath" /> and returns the rows that were written.</summary>
        public static List<BakedBodyOutfitEntry> Rebuild()
        {
            var entries = BuildEntries();
            WriteTable(entries);
            return entries;
        }

        /// <summary>Parses every readable sidecar; a malformed one is skipped with one warning.</summary>
        public static List<BakedBodyOutfitEntry> BuildEntries()
        {
            var entries = new List<BakedBodyOutfitEntry>();
            var paths = FindSidecars();
            for (var i = 0; i < paths.Count; i++)
                TryAddSidecar(paths[i], entries);

            return entries;
        }

        private static List<string> FindSidecars()
        {
            var paths = new List<string>();
            if (!Directory.Exists(CrowdFolder)) return paths;

            var found = Directory.GetFiles(CrowdFolder, "*" + SidecarSuffix, SearchOption.TopDirectoryOnly);
            for (var i = 0; i < found.Length; i++)
                paths.Add(found[i].Replace('\\', '/'));

            paths.Sort(StringComparer.Ordinal);
            return paths;
        }

        private static void TryAddSidecar(string path, List<BakedBodyOutfitEntry> entries)
        {
            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[BakedBodyOutfitTableBuilder] skipped " + path + ": " + exception.Message);
                return;
            }

            var ok = BakedBodyOutfitSidecarParser.TryParse(
                json, Deserialize, SerializeProfile, out var entry, out var error);
            if (!ok)
            {
                Debug.LogWarning("[BakedBodyOutfitTableBuilder] skipped malformed sidecar " + path + ": " + error);
                return;
            }

            entries.Add(entry);
        }

        private static CivilianSidecar Deserialize(string json)
        {
            return JsonUtility.FromJson<CivilianSidecar>(json);
        }

        private static string SerializeProfile(CivilianProfileData profile)
        {
            return JsonUtility.ToJson(profile, true);
        }

        private static void WriteTable(List<BakedBodyOutfitEntry> entries)
        {
            if (entries.Count == 0)
            {
                Debug.LogWarning("[BakedBodyOutfitTableBuilder] no readable sidecars under " + CrowdFolder +
                                 "; " + TablePath + " was left untouched.");
                return;
            }

            EnsureTableFolder();
            var table = AssetDatabase.LoadAssetAtPath<BakedBodyOutfitTable>(TablePath);
            if (table == null)
            {
                table = ScriptableObject.CreateInstance<BakedBodyOutfitTable>();
                AssetDatabase.CreateAsset(table, TablePath);
            }

            table.SetEntries(entries);
            EditorUtility.SetDirty(table);
            // Scoped save: a project-wide SaveAssets() would flush other sessions' dirty assets in the shared editor.
            AssetDatabase.SaveAssetIfDirty(table);
        }

        private static void EnsureTableFolder()
        {
            if (AssetDatabase.IsValidFolder(TableFolder)) return;

            var parent = TableFolder.Substring(0, TableFolder.LastIndexOf('/'));
            var leaf = TableFolder.Substring(TableFolder.LastIndexOf('/') + 1);
            if (!AssetDatabase.IsValidFolder(parent))
            {
                var root = parent.Substring(0, parent.LastIndexOf('/'));
                AssetDatabase.CreateFolder(root, parent.Substring(parent.LastIndexOf('/') + 1));
            }

            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
#endif
