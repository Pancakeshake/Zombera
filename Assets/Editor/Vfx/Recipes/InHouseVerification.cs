using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Re-imports every generated asset and fails Generate on any mismatch with catalog/rows.</summary>
    public static class InHouseVerification
    {
        public static void Verify(InHouseAssetSet set, List<string> failures)
        {
            VerifyCatalogKeys(failures);
            var definitions = LoadDefinitions(failures);
            VerifyDefinitionKeys(definitions, failures);
            VerifyPrefabs(definitions, failures);
            var provider = Reload<InHouseProvider>(VfxRecipeUtility.ProviderPath, failures);
            VerifyProvider(provider, definitions, failures);
            var settings = Reload<VfxSettings>(VfxRecipeUtility.SettingsPath, failures);
            VerifySettings(settings, provider, set.Rows, definitions, failures);
        }

        private static void VerifyCatalogKeys(List<string> failures)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < InHouseCatalog.All.Length; i++)
            {
                if (seen.Add(InHouseCatalog.All[i].KeyId)) continue;
                failures.Add("catalog: duplicate key " + InHouseCatalog.All[i].KeyId);
            }
        }

        private static VfxEffectDefinition[] LoadDefinitions(List<string> failures)
        {
            var definitions = new VfxEffectDefinition[InHouseCatalog.All.Length];
            for (var i = 0; i < definitions.Length; i++)
            {
                var path = DefinitionPath(InHouseCatalog.All[i]);
                definitions[i] = Reload<VfxEffectDefinition>(path, failures);
            }

            return definitions;
        }

        private static void VerifyDefinitionKeys(VfxEffectDefinition[] definitions, List<string> failures)
        {
            var found = new string[definitions.Length];
            for (var i = 0; i < definitions.Length; i++)
            {
                found[i] = definitions[i] == null ? string.Empty : definitions[i].KeyId;
            }

            Array.Sort(found, StringComparer.Ordinal);
            var expected = InHouseCatalog.KeyIds();
            if (found.Length != expected.Length)
            {
                failures.Add("definitions: expected " + expected.Length + ", found " + found.Length);
                return;
            }

            for (var i = 0; i < expected.Length; i++)
            {
                if (string.Equals(found[i], expected[i], StringComparison.Ordinal)) continue;
                failures.Add("definitions: key set differs at " + expected[i] + " vs " + found[i]);
                return;
            }
        }

        private static void VerifyPrefabs(VfxEffectDefinition[] definitions, List<string> failures)
        {
            for (var i = 0; i < definitions.Length; i++)
            {
                var definition = definitions[i];
                var effect = InHouseCatalog.All[i];
                if (definition == null) continue;
                if (definition.NearPrefab == null) failures.Add(effect.Name + ": nearPrefab is null");
                if (effect.HasMid && definition.MidPrefab == null) failures.Add(effect.Name + ": midPrefab is null");
                if (effect.HasFar && definition.FarPrefab == null) failures.Add(effect.Name + ": farPrefab is null");
            }
        }

        private static void VerifyProvider(
            InHouseProvider provider,
            VfxEffectDefinition[] definitions,
            List<string> failures)
        {
            if (provider == null) return;
            var listed = provider.Definitions;
            if (listed == null || listed.Length != definitions.Length)
            {
                failures.Add("provider: expected " + definitions.Length + " definitions, found " +
                             (listed == null ? 0 : listed.Length));
                return;
            }

            for (var i = 0; i < definitions.Length; i++)
            {
                var key = InHouseCatalog.All[i].KeyId;
                if (Contains(listed, key)) continue;
                failures.Add("provider: missing " + key);
            }
        }

        private static void VerifySettings(
            VfxSettings settings,
            InHouseProvider provider,
            InHouseImpactRow[] rows,
            VfxEffectDefinition[] definitions,
            List<string> failures)
        {
            if (settings == null) return;
            var rowsActual = settings.ImpactRows;
            if (rowsActual == null || rowsActual.Length != rows.Length)
            {
                failures.Add("settings: expected " + rows.Length + " impact rows, found " +
                             (rowsActual == null ? 0 : rowsActual.Length));
            }

            var assets = settings.ProviderAssets;
            if (assets == null || assets.Length != 1 || assets[0] != provider)
            {
                failures.Add("settings: provider is not listed");
            }
            if (settings.DecalMaterial == null) failures.Add("settings: decalMaterial is null");

            for (var i = 0; i < rows.Length; i++)
            {
                if (string.IsNullOrEmpty(rows[i].EffectKey)) continue;
                if (ContainsKey(definitions, rows[i].EffectKey)) continue;
                failures.Add("row: effect key does not resolve: " + rows[i].EffectKey);
            }
        }

        private static bool Contains(VfxEffectDefinition[] definitions, string key)
        {
            for (var i = 0; i < definitions.Length; i++)
            {
                if (definitions[i] != null && definitions[i].KeyId == key) return true;
            }

            return false;
        }

        private static bool ContainsKey(VfxEffectDefinition[] definitions, string key)
        {
            return Contains(definitions, key);
        }

        private static string DefinitionPath(InHouseEffect effect)
        {
            return VfxRecipeUtility.DefinitionRoot + "/" + effect.Name + ".asset";
        }

        private static T Reload<T>(string assetPath, List<string> failures) where T : UnityEngine.Object
        {
            AssetDatabase.ImportAsset(
                assetPath,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (asset == null) failures.Add("missing asset: " + assetPath);
            return asset;
        }
    }
}
