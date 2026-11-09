// Applies tools/money/item-values.json to ItemDefinition assets. Dry run is the default menu action.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Editor.Economy
{
    public static class ApplyItemValuesTool
    {
        private const string ValuesRelativePath = "tools/money/item-values.json";

        [MenuItem("Tools/Economy/Apply Item Values (dry run)")]
        public static void DryRun()
        {
            Run(false);
        }

        [MenuItem("Tools/Economy/Apply Item Values (apply)")]
        public static void Apply()
        {
            Run(true);
        }

        private static void Run(bool apply)
        {
            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            if (string.IsNullOrEmpty(projectRoot))
            {
                Debug.LogError("[Economy] Could not resolve the project root.");
                return;
            }

            var valuesPath = Path.Combine(projectRoot, ValuesRelativePath);
            if (!File.Exists(valuesPath))
            {
                Debug.LogError("[Economy] Item values file not found: " + valuesPath);
                return;
            }

            ItemValueTable values;
            try
            {
                values = ItemValueTable.Parse(File.ReadAllText(valuesPath));
            }
            catch (Exception ex)
            {
                Debug.LogError("[Economy] Could not parse " + ValuesRelativePath + ": " + ex.Message);
                return;
            }

            var registries = LoadRegistries();
            if (registries.Count == 0)
            {
                Debug.LogError("[Economy] No ItemSaveRegistry asset found under Assets.");
                return;
            }

            var missing = new List<string>();
            var changed = 0;
            for (var i = 0; i < values.Ids.Count; i++)
            {
                var id = values.Ids[i];
                var definition = FindDefinition(registries, id);
                if (definition == null)
                {
                    missing.Add(id);
                    continue;
                }

                if (!values.TryGet(id, out var value)) continue;
                var target = string.Equals(id, EconomyIds.CurrencyCash, StringComparison.Ordinal)
                    ? 1
                    : Mathf.Max(0, (int)Math.Round(value.Value));
                if (definition.economyValue == target) continue;

                definition.economyValue = target;
                changed++;
                if (apply)
                {
                    EditorUtility.SetDirty(definition);
                    // Save only this asset: SaveAssets() would rewrite every other dirty asset in the project.
                    AssetDatabase.SaveAssetIfDirty(definition);
                }
            }

            LogReport(apply, values.Count, changed, missing);
        }

        private static List<ItemSaveRegistry> LoadRegistries()
        {
            var registries = new List<ItemSaveRegistry>();
            var guids = AssetDatabase.FindAssets("t:ItemSaveRegistry", new[] { "Assets" });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(path);
                if (registry != null && !registries.Contains(registry)) registries.Add(registry);
            }

            return registries;
        }

        private static ItemDefinition FindDefinition(List<ItemSaveRegistry> registries, string id)
        {
            for (var i = 0; i < registries.Count; i++)
            {
                var definition = registries[i].GetItemExact(id);
                if (definition != null) return definition;
            }

            return null;
        }

        private static void LogReport(bool apply, int valueCount, int changed, List<string> missing)
        {
            var builder = new StringBuilder();
            builder.Append("[Economy] Item values ").Append(apply ? "applied" : "checked (dry run)")
                .Append(": ").Append(changed).Append(" changed, ").Append(missing.Count)
                .Append(" missing of ").Append(valueCount).Append('.');
            if (missing.Count > 0)
            {
                builder.Append("\nMissing ids (author them in Inventory Storage, not here): ");
                for (var i = 0; i < missing.Count; i++)
                {
                    if (i > 0) builder.Append(", ");
                    builder.Append(missing[i]);
                }
            }

            if (apply)
            {
                Debug.Log(builder.ToString());
                return;
            }

            Debug.Log(builder.ToString());
        }
    }
}
