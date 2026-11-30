// Editor sync, geometric validation, and prefab bake wiring for canonical Track D
// interior prop bindings (scripts/orch/world-viewer/interior-lab/interior-prop-bindings.json
// -> Assets/Resources/Interiors/interior-prop-bindings.json).

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    public static class InteriorBindingsAssetSync
    {
        public const string SourceRelativePath = "scripts/orch/world-viewer/interior-lab/interior-prop-bindings.json";
        public const string ResourceAssetPath = "Assets/Resources/Interiors/interior-prop-bindings.json";

        [MenuItem("Tools/Zombera/Interiors/Sync Canonical Prop Bindings from Orch")]
        private static void SyncFromOrchMenu()
        {
            var msg = SyncIfChanged(false);
            Debug.Log("[InteriorBindingsAssetSync] " + msg);
        }

        [MenuItem("Tools/Zombera/Interiors/Validate Canonical Prop Bindings")]
        private static void ValidateBindingsMenu()
        {
            var summary = ValidateCanonicalBindings(out _, out _, out var violations);
            if (violations > 0) Debug.LogError("[InteriorBindingsAssetSync] " + summary);
            else Debug.Log("[InteriorBindingsAssetSync] " + summary);
        }

        /// <summary>Copies canonical Track D bindings JSON into Assets/Resources/Interiors if newer/different.</summary>
        public static string SyncIfChanged(bool quiet = false)
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var srcPath = Path.Combine(projectRoot, SourceRelativePath);
            var dstPath = Path.Combine(projectRoot, ResourceAssetPath);

            if (!File.Exists(srcPath))
                return "source not found (skipped): " + SourceRelativePath;

            var srcBytes = File.ReadAllBytes(srcPath);
            var needsWrite = !File.Exists(dstPath) || !BytesEqual(File.ReadAllBytes(dstPath), srcBytes);
            if (needsWrite)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dstPath));
                File.WriteAllBytes(dstPath, srcBytes);
                AssetDatabase.ImportAsset(ResourceAssetPath, ImportAssetOptions.ForceUpdate);
                InteriorPropBindingsCatalog.ClearCache();
            }

            var catalog = InteriorPropBindingsCatalog.Parse(File.ReadAllText(dstPath));
            var status = needsWrite ? "synced" : "up-to-date";
            var summary = $"{status}: schema=v{catalog.SchemaVersion}, props={catalog.Props.Count}, " +
                          $"blueprints={catalog.Buildings.Count}, kinds={catalog.InteractionKinds.Count}";
            if (!quiet && needsWrite) Debug.Log("[InteriorBindingsAssetSync] " + summary);
            return summary;
        }

        /// <summary>Validates every canonical blueprint against room bounds and door clearances.</summary>
        public static string ValidateCanonicalBindings(
            out int totalProps,
            out int totalSockets,
            out int totalViolations)
        {
            totalProps = 0;
            totalSockets = 0;
            totalViolations = 0;

            var catalog = LoadEditorCatalog();
            if (catalog == null || catalog.Buildings.Count == 0)
                return "validation failed: catalog missing or empty at " + ResourceAssetPath;

            var props = new List<InteriorResolvedProp>(128);
            var sockets = new List<InteriorInteractionSocket>(16);
            var violations = new List<InteriorLayoutViolation>(16);

            foreach (var kvp in catalog.Buildings)
            {
                if (!InteriorCanonicalRoomLayouts.TryGet(kvp.Key, out var layout)) continue;
                props.Clear();
                sockets.Clear();
                violations.Clear();

                InteriorLayoutResolver.ResolveBuilding(
                    catalog,
                    kvp.Value,
                    Matrix4x4.identity,
                    layout.RoomRects,
                    layout.DefaultStoreyHeight,
                    1,
                    props,
                    sockets,
                    layout.LayoutCenterXZ);

                InteriorLayoutValidator.Validate(props, layout.DoorExclusions, violations);
                totalProps += props.Count;
                totalSockets += sockets.Count;
                totalViolations += violations.Count;
            }

            return $"schema=v{catalog.SchemaVersion}, buildings={catalog.Buildings.Count}, " +
                   $"props={totalProps}, sockets={totalSockets}, violations={totalViolations}";
        }

        /// <summary>Attaches a pre-configured InteriorPropDresserComponent onto baked storey chunks when matched.</summary>
        public static void EnsureDresserOnStoreyChunk(
            GameObject chunkClone,
            string archetypeKey,
            int storeyIndex,
            float storeyHeight)
        {
            if (chunkClone == null || storeyIndex < 0 || string.IsNullOrWhiteSpace(archetypeKey))
                return;

            var catalog = LoadEditorCatalog();
            if (catalog == null || !catalog.TryResolveBlueprint(archetypeKey, out var blueprint))
                return;

            var dresser = chunkClone.GetComponent<InteriorPropDresserComponent>();
            if (dresser == null) dresser = chunkClone.AddComponent<InteriorPropDresserComponent>();

            var so = new SerializedObject(dresser);
            so.FindProperty("_buildingId").stringValue = blueprint.BuildingId;
            so.FindProperty("_floorFilter").intValue = storeyIndex;
            so.FindProperty("_storeyHeight").floatValue = storeyHeight > 0.5f ? storeyHeight : 3f;
            so.FindProperty("_autoRegisterOnEnable").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static InteriorPropBindingsCatalog LoadEditorCatalog()
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dstPath = Path.Combine(projectRoot, ResourceAssetPath);
            if (File.Exists(dstPath))
                return InteriorPropBindingsCatalog.Parse(File.ReadAllText(dstPath));

            return InteriorPropBindingsCatalog.Default;
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }
}
#endif
