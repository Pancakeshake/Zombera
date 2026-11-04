using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Writes artifacts/vfx/provider-report.json after every pack import.</summary>
    public static class VfxProviderReport
    {
        [MenuItem("Zombera/VFX/Provider Report")]
        public static void Generate()
        {
            var settings = VfxSettings.Load();
            var keys = new VfxKeyRegistry();
            var providers = settings.BuildProviders(keys);
            var keyIds = CollectKeys(settings);
            var json = BuildJson(settings, providers, keys, keyIds);
            WriteReport(json);
            Debug.Log("[Vfx] Provider report written.");
        }

        private static List<string> CollectKeys(VfxSettings settings)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var ordered = new List<string>(32);
            var assets = settings.ProviderAssets;
            if (assets != null)
            {
                for (var i = 0; i < assets.Length; i++)
                {
                    if (assets[i] is VfxPackProvider pack) AddDefinitions(pack.Definitions, seen, ordered);
                    else if (assets[i] is InHouseProvider house) AddDefinitions(house.Definitions, seen, ordered);
                }
            }

            var rows = settings.ImpactRows;
            if (rows != null)
            {
                for (var i = 0; i < rows.Length; i++) AddKey(rows[i].EffectKey, seen, ordered);
            }

            return ordered;
        }

        private static void AddDefinitions(
            VfxEffectDefinition[] definitions,
            HashSet<string> seen,
            List<string> ordered)
        {
            if (definitions == null) return;
            for (var i = 0; i < definitions.Length; i++)
            {
                if (definitions[i] != null) AddKey(definitions[i].KeyId, seen, ordered);
            }
        }

        private static void AddKey(string key, HashSet<string> seen, List<string> ordered)
        {
            if (string.IsNullOrEmpty(key) || !seen.Add(key)) return;
            ordered.Add(key);
        }

        private static string BuildJson(
            VfxSettings settings,
            IVfxProvider[] providers,
            VfxKeyRegistry keys,
            List<string> keyIds)
        {
            var builder = new StringBuilder(2048);
            builder.Append("{\n  \"generated\": \"");
            builder.Append(DateTime.UtcNow.ToString("o"));
            builder.Append("\",\n  \"keyCount\": ");
            builder.Append(keyIds.Count);
            builder.Append(",\n  \"keys\": [\n");

            for (var i = 0; i < keyIds.Count; i++)
            {
                AppendKey(builder, keyIds[i], providers, keys, i == keyIds.Count - 1);
            }

            builder.Append("  ]\n}\n");
            return builder.ToString();
        }

        private static void AppendKey(
            StringBuilder builder,
            string keyId,
            IVfxProvider[] providers,
            VfxKeyRegistry keys,
            bool last)
        {
            var key = keys.GetOrRegister(keyId);
            var winner = FindWinner(key, providers, out var definition);
            builder.Append("    {\"key\": \"");
            AppendEscaped(builder, keyId);
            builder.Append("\", \"provider\": \"");
            AppendEscaped(builder, winner == null ? string.Empty : winner.ProviderId);
            builder.Append("\", \"category\": \"");
            builder.Append(definition == null ? "None" : definition.Category.ToString());
            builder.Append("\", \"overdraw\": \"");
            builder.Append(definition == null ? "None" : definition.Overdraw.ToString());
            builder.Append("\", \"missingRefs\": [");
            AppendMissing(builder, definition);
            builder.Append("], \"nonUrpShaders\": [");
            AppendShaders(builder, definition);
            builder.Append("]}");
            if (!last) builder.Append(',');
            builder.Append('\n');
        }

        private static IVfxProvider FindWinner(
            VfxKey key,
            IVfxProvider[] providers,
            out VfxEffectDefinition definition)
        {
            definition = null;
            for (var i = 0; i < providers.Length; i++)
            {
                var provider = providers[i];
                if (provider == null) continue;
                if (!TryAnyBand(provider, key, out definition)) continue;
                return provider;
            }

            return null;
        }

        private static bool TryAnyBand(
            IVfxProvider provider,
            VfxKey key,
            out VfxEffectDefinition definition)
        {
            definition = null;
            if (provider.TryResolve(key, VfxLodBand.Near, out definition) && definition != null) return true;
            if (provider.TryResolve(key, VfxLodBand.Mid, out definition) && definition != null) return true;
            return provider.TryResolve(key, VfxLodBand.Far, out definition) && definition != null;
        }

        private static void AppendMissing(StringBuilder builder, VfxEffectDefinition definition)
        {
            if (definition == null) return;
            var first = true;
            AppendMissing(builder, "near", definition.NearPrefab == null, ref first);
            AppendMissing(builder, "mid", definition.MidPrefab == null, ref first);
            AppendMissing(builder, "far", definition.FarPrefab == null, ref first);
        }

        private static void AppendMissing(StringBuilder builder, string name, bool missing, ref bool first)
        {
            if (!missing) return;
            if (!first) builder.Append(", ");
            builder.Append('"');
            builder.Append(name);
            builder.Append('"');
            first = false;
        }

        private static void AppendShaders(StringBuilder builder, VfxEffectDefinition definition)
        {
            if (definition == null) return;
            var names = new HashSet<string>(StringComparer.Ordinal);
            AddShaders(definition.NearPrefab, names);
            AddShaders(definition.MidPrefab, names);
            AddShaders(definition.FarPrefab, names);

            var first = true;
            foreach (var name in names)
            {
                if (IsUrp(name)) continue;
                if (!first) builder.Append(", ");
                builder.Append('"');
                AppendEscaped(builder, name);
                builder.Append('"');
                first = false;
            }
        }

        private static void AddShaders(GameObject prefab, HashSet<string> names)
        {
            if (prefab == null) return;
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var material = renderers[i].sharedMaterial;
                if (material != null && material.shader != null) names.Add(material.shader.name);
            }
        }

        private static bool IsUrp(string shaderName)
        {
            return shaderName.StartsWith("Universal Render Pipeline", StringComparison.Ordinal)
                   || shaderName.StartsWith("Shader Graphs", StringComparison.Ordinal)
                   || shaderName.StartsWith("Vefects/", StringComparison.Ordinal)
                   || shaderName.StartsWith("Zombera/", StringComparison.Ordinal);
        }

        private static void AppendEscaped(StringBuilder builder, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '"' || c == '\\') builder.Append('\\');
                builder.Append(c);
            }
        }

        private static void WriteReport(string json)
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var folder = Path.Combine(projectRoot, "artifacts", "vfx");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "provider-report.json"), json);
            AssetDatabase.Refresh();
        }
    }
}
