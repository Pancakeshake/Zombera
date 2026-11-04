using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Re-imports every generated asset and fails Generate on any mismatch with catalog/rows/pack.</summary>
    public static class InHouseVerification
    {
        private const string PackAssetRoot = "Assets/Vefects/";

        public static void Verify(InHouseAssetSet set, List<string> failures)
        {
            VerifyCatalogKeys(failures);
            var definitions = LoadDefinitions(failures);
            VerifyDefinitionKeys(definitions, failures);
            VerifyPrefabs(definitions, failures);
            var provider = Reload<InHouseProvider>(VfxRecipeUtility.ProviderPath, failures);
            VerifyProvider(provider, definitions, failures);
            var fire = VerifyFire(failures);
            var explosion = VerifyExplosion(failures);
            var settings = Reload<VfxSettings>(VfxRecipeUtility.SettingsPath, failures);
            VerifySettings(settings, provider, fire, explosion, set.Rows, definitions, failures);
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
                definitions[i] = Reload<VfxEffectDefinition>(DefinitionPath(InHouseCatalog.All[i]), failures);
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
                if (definition.LongLived != effect.LongLived)
                    failures.Add(effect.Name + ": longLived flag differs from the catalog");
                VerifyPrefabBands(definition, effect, failures);
                if (effect.LongLived) VerifyLoop(definition, effect.Name, failures);
            }
        }

        private static void VerifyPrefabBands(
            VfxEffectDefinition definition,
            InHouseEffect effect,
            List<string> failures)
        {
            if (effect.FarOnly)
            {
                if (definition.NearPrefab != null || definition.MidPrefab != null)
                    failures.Add(effect.Name + ": far-only definition has a near/mid prefab");
                if (definition.FarPrefab == null) failures.Add(effect.Name + ": farPrefab is null");
                return;
            }

            if (definition.NearPrefab == null) failures.Add(effect.Name + ": nearPrefab is null");
            if (effect.HasMid && definition.MidPrefab == null) failures.Add(effect.Name + ": midPrefab is null");
            if (effect.HasFar && definition.FarPrefab == null) failures.Add(effect.Name + ": farPrefab is null");
        }

        private static void VerifyLoop(VfxEffectDefinition definition, string name, List<string> failures)
        {
            VerifyLoopPrefab(definition.NearPrefab, name + " near", failures);
            VerifyLoopPrefab(definition.MidPrefab, name + " mid", failures);
            VerifyLoopPrefab(definition.FarPrefab, name + " far", failures);
        }

        private static void VerifyLoopPrefab(GameObject prefab, string label, List<string> failures)
        {
            if (prefab == null || HasLoopingSystem(prefab)) return;
            failures.Add("long-lived: " + label + " has no looping ParticleSystem");
        }

        private static void VerifyProvider(
            InHouseProvider provider,
            VfxEffectDefinition[] definitions,
            List<string> failures)
        {
            if (provider == null) return;
            if (provider.Fallback != null) failures.Add("provider: in-house must not carry a fallback");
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

        private static VfxPackProvider VerifyFire(List<string> failures)
        {
            if (!VefectsFireProviderBuilder.PackExists()) return null;
            var provider = Reload<VfxPackProvider>(VfxRecipeUtility.FireProviderPath, failures);
            if (provider == null) return null;

            var listed = provider.Definitions;
            if (listed == null || listed.Length != VefectsFireCatalog.All.Length)
            {
                failures.Add("fire provider: expected " + VefectsFireCatalog.All.Length + " definitions, found " +
                             (listed == null ? 0 : listed.Length));
            }

            for (var i = 0; i < VefectsFireCatalog.All.Length; i++)
            {
                var entry = VefectsFireCatalog.All[i];
                var definition = FindDefinition(listed, entry.KeyId);
                if (definition == null)
                {
                    failures.Add("fire provider: missing " + entry.KeyId);
                    continue;
                }

                VerifyFireDefinition(definition, entry, failures);
            }

            return provider;
        }

        private static void VerifyFireDefinition(
            VfxEffectDefinition definition,
            VefectsFireEntry entry,
            List<string> failures)
        {
            if (definition.Category != VfxCategory.Fire) failures.Add(entry.KeyId + ": category is not Fire");
            if (definition.Overdraw != entry.Overdraw) failures.Add(entry.KeyId + ": overdraw differs from the table");
            if (!definition.LongLived) failures.Add(entry.KeyId + ": longLived is false");
            VerifyPackPrefab(definition.NearPrefab, entry.KeyId, "near", failures);
            VerifyPackPrefab(definition.MidPrefab, entry.KeyId, "mid", failures);
            if (definition.FarPrefab != null) failures.Add(entry.KeyId + ": farPrefab must be null");
        }

        private static void VerifyPackPrefab(GameObject prefab, string key, string band, List<string> failures)
        {
            if (prefab == null)
            {
                failures.Add(key + ": " + band + "Prefab is null");
                return;
            }

            if (!AssetDatabase.GetAssetPath(prefab).StartsWith(PackAssetRoot, StringComparison.Ordinal))
                failures.Add(key + ": " + band + "Prefab is not a pack asset");
            if (HasLight(prefab)) failures.Add(key + ": " + band + "Prefab contains a Light");
            if (!HasLoopingSystem(prefab)) failures.Add(key + ": " + band + "Prefab has no looping ParticleSystem");
        }

        private static VfxPackProvider VerifyExplosion(List<string> failures)
        {
            if (!VefectsExplosionProviderBuilder.PackExists()) return null;
            var provider = Reload<VfxPackProvider>(VefectsExplosionTable.ProviderPath, failures);
            if (provider == null) return null;

            var listed = provider.Definitions;
            if (listed == null || listed.Length != VefectsExplosionTable.All.Length)
            {
                failures.Add("explosion provider: expected " + VefectsExplosionTable.All.Length +
                             " definitions, found " + (listed == null ? 0 : listed.Length));
            }

            for (var i = 0; i < VefectsExplosionTable.All.Length; i++)
            {
                var entry = VefectsExplosionTable.All[i];
                var definition = FindDefinition(listed, entry.KeyId);
                if (definition == null)
                {
                    failures.Add("explosion provider: missing " + entry.KeyId);
                    continue;
                }

                VerifyExplosionDefinition(definition, entry, failures);
            }

            return provider;
        }

        private static void VerifyExplosionDefinition(
            VfxEffectDefinition definition,
            VefectsExplosionEntry entry,
            List<string> failures)
        {
            if (definition.Category != entry.Category) failures.Add(entry.KeyId + ": category differs from the table");
            if (definition.Overdraw != entry.Overdraw) failures.Add(entry.KeyId + ": overdraw differs from the table");
            if (definition.MidIsStripped != entry.MidStripped)
                failures.Add(entry.KeyId + ": midIsStripped differs from the table");
            if (definition.LargeNearCap != entry.LargeNearCap)
                failures.Add(entry.KeyId + ": largeNearCap differs from the table");
            if (definition.LightSeconds != entry.LightSeconds)
                failures.Add(entry.KeyId + ": lightSeconds differs from the table");
            if (definition.FarPrefab != null) failures.Add(entry.KeyId + ": farPrefab must be null");
            VerifyExplosionPrefab(definition.NearPrefab, entry.KeyId, "near", failures);
            if (entry.MidStripped)
            {
                if (definition.MidPrefab != definition.NearPrefab)
                    failures.Add(entry.KeyId + ": stripped mid must reference the near prefab");
                return;
            }

            VerifyExplosionPrefab(definition.MidPrefab, entry.KeyId, "mid", failures);
        }

        private static void VerifyExplosionPrefab(GameObject prefab, string key, string band, List<string> failures)
        {
            if (prefab == null)
            {
                failures.Add(key + ": " + band + "Prefab is null");
                return;
            }

            if (!AssetDatabase.GetAssetPath(prefab).StartsWith(PackAssetRoot, StringComparison.Ordinal))
                failures.Add(key + ": " + band + "Prefab is not a pack asset");
        }

        private static void VerifySettings(
            VfxSettings settings,
            InHouseProvider provider,
            VfxPackProvider fire,
            VfxPackProvider explosion,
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

            VerifyProviderOrder(settings.ProviderAssets, provider, fire, explosion, failures);
            if (settings.DecalMaterial == null) failures.Add("settings: decalMaterial is null");
            if (settings.DustMotesHeightThreshold <= 0f) failures.Add("settings: dustMotesHeightThreshold is not positive");

            for (var i = 0; i < rows.Length; i++)
            {
                if (string.IsNullOrEmpty(rows[i].EffectKey)) continue;
                if (Contains(definitions, rows[i].EffectKey)) continue;
                failures.Add("row: effect key does not resolve: " + rows[i].EffectKey);
            }
        }

        private static void VerifyProviderOrder(
            ScriptableObject[] assets,
            InHouseProvider provider,
            VfxPackProvider fire,
            VfxPackProvider explosion,
            List<string> failures)
        {
            var expected = new ScriptableObject[(explosion == null ? 0 : 1) + (fire == null ? 0 : 1) + 1];
            var index = 0;
            if (explosion != null) expected[index++] = explosion;
            if (fire != null) expected[index++] = fire;
            expected[index] = provider;
            if (assets == null || assets.Length != expected.Length)
            {
                failures.Add("settings: expected " + expected.Length + " providers, found " +
                             (assets == null ? 0 : assets.Length));
                return;
            }

            for (var i = 0; i < expected.Length; i++)
            {
                if (assets[i] == expected[i]) continue;
                failures.Add("settings: provider " + i + " is out of order (expected " +
                             (expected[i] == null ? "null" : expected[i].name) + ")");
                return;
            }
        }

        private static VfxEffectDefinition FindDefinition(VfxEffectDefinition[] definitions, string key)
        {
            if (definitions == null) return null;
            for (var i = 0; i < definitions.Length; i++)
            {
                if (definitions[i] != null && definitions[i].KeyId == key) return definitions[i];
            }

            return null;
        }

        private static bool HasLight(GameObject prefab)
        {
            return prefab.GetComponentsInChildren<Light>(true).Length > 0;
        }

        private static bool HasLoopingSystem(GameObject prefab)
        {
            var systems = prefab.GetComponentsInChildren<ParticleSystem>(true);
            for (var i = 0; i < systems.Length; i++)
            {
                if (systems[i].main.loop) return true;
            }

            return false;
        }

        private static bool Contains(VfxEffectDefinition[] definitions, string key)
        {
            for (var i = 0; i < definitions.Length; i++)
            {
                if (definitions[i] != null && definitions[i].KeyId == key) return true;
            }

            return false;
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
