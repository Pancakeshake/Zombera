// Relink half of HousePlanBaker: re-assigns every plan asset's storey/roof chunk references after the chunk prefabs
// have been imported. The bake assigns them inside StartAssetEditing, before the freshly saved prefabs exist as
// imported assets, so those references serialize as null. This pass runs OUTSIDE that block and updates each plan
// in place (same asset, same GUID); nothing is deleted or recreated. QueueRelink is the job face: relink only, and
// it opens no prefab other than the plan assets.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    public static partial class HousePlanBaker
    {
        private const string PlanSuffix = "_Plan";
        private const string MissingMarker = "missing=";

        [MenuItem("Tools/World/House Interiors/Relink Chunk References")]
        private static void RelinkChunksMenu()
        {
            var summary = RelinkChunks();
            AssetDatabase.SaveAssets();
            Debug.Log("[HousePlanBaker] " + summary);
        }

        /// <summary>
        ///     Re-points every plan's chunk references at the prefabs sitting beside it and returns the run summary.
        ///     Must run outside StartAssetEditing so the chunk prefabs are imported assets, not pending files.
        /// </summary>
        public static string RelinkChunks()
        {
            var summary = new RelinkSummary();
            if (!AssetDatabase.IsValidFolder(ChunkRoot)) return summary.ToString();

            var planPaths = CollectPlanPaths();
            for (var i = 0; i < planPaths.Count; i++) RelinkOne(planPaths[i], summary);
            return summary.ToString();
        }

        /// <summary>Queues the relink-only job; returns the queue verdict.</summary>
        public static string QueueRelink() =>
            EditorJobQueue.TryBegin("house plan relink", RunQueuedRelink, out var error)
                ? "QUEUED -> house plan relink"
                : "REFUSED: " + error;

        private static EditorJobResult RunQueuedRelink()
        {
            var summary = RelinkChunks();
            AssetDatabase.SaveAssets();
            if (!TryReadCount(summary, MissingMarker, out var missing))
                return EditorJobResult.Failure("house plan relink: no summary", summary);
            if (missing > 0)
                return EditorJobResult.Failure(
                    "house plan relink: " + missing + " plan(s) missing chunk prefabs", summary);
            return EditorJobResult.Success(summary);
        }

        private static List<string> CollectPlanPaths()
        {
            var paths = new List<string>();
            var guids = AssetDatabase.FindAssets("t:ScriptableObject", new[] { ChunkRoot });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.EndsWith(PlanSuffix + ".asset", StringComparison.OrdinalIgnoreCase)) paths.Add(path);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static void RelinkOne(string planPath, RelinkSummary summary)
        {
            summary.Plans++;
            var asset = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(planPath);
            if (asset == null)
            {
                summary.AddMissing(Path.GetFileName(planPath), "plan asset did not load");
                return;
            }

            var folder = (Path.GetDirectoryName(planPath) ?? string.Empty).Replace('\\', '/');
            var baseName = PlanBaseName(planPath);
            var storeys = LoadStoreyChunks(folder, baseName);
            var roof = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/" + baseName + "_Roof.prefab");
            if (storeys.Count == 0 && roof == null)
            {
                summary.AddMissing(baseName, "no chunk prefabs");
                return;
            }

            if (!TryAssignChunks(asset, storeys, roof))
            {
                summary.AddMissing(baseName, "serialized fields not found");
                return;
            }

            summary.Linked++;
        }

        /// <summary>Loads S0, S1, ... from the plan's folder until the first missing prefab.</summary>
        private static List<GameObject> LoadStoreyChunks(string folder, string baseName)
        {
            var storeys = new List<GameObject>(8);
            for (var index = 0; ; index++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    folder + "/" + baseName + "_S" + index + ".prefab");
                if (prefab == null) return storeys;
                storeys.Add(prefab);
            }
        }

        /// <summary>
        ///     Writes the references through a SerializedObject, preserving any larger existing storey array (a storey
        ///     with no parts keeps its null slot) so runtime indexing by storey still lines up.
        /// </summary>
        private static bool TryAssignChunks(HousePlanAsset asset, List<GameObject> storeys, GameObject roof)
        {
            var serialized = new SerializedObject(asset);
            var storeyProperty = serialized.FindProperty("_storeyChunks");
            var roofProperty = serialized.FindProperty("_roofChunk");
            if (storeyProperty == null || roofProperty == null) return false;

            var size = Mathf.Max(storeyProperty.arraySize, storeys.Count);
            var values = new GameObject[size];
            for (var i = 0; i < storeys.Count; i++) values[i] = storeys[i];
            SetObjectArray(storeyProperty, values);
            roofProperty.objectReferenceValue = roof;
            if (serialized.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(asset);
            return true;
        }

        private static string PlanBaseName(string planPath)
        {
            var fileName = Path.GetFileNameWithoutExtension(planPath);
            return fileName.EndsWith(PlanSuffix, StringComparison.OrdinalIgnoreCase)
                ? fileName.Substring(0, fileName.Length - PlanSuffix.Length)
                : fileName;
        }

        /// <summary>Parses the "missing=N" token from a relink summary; false means it has no summary shape.</summary>
        private static bool TryReadCount(string summary, string marker, out int count)
        {
            count = 0;
            if (string.IsNullOrEmpty(summary)) return false;

            var at = summary.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return false;

            var start = at + marker.Length;
            var end = start;
            while (end < summary.Length && char.IsDigit(summary[end])) end++;
            if (end == start) return false;
            return int.TryParse(summary.Substring(start, end - start), out count);
        }

        /// <summary>Mutable run totals; <see cref="ToString"/> is the string <see cref="RelinkChunks"/> returns.</summary>
        private sealed class RelinkSummary
        {
            internal int Plans;
            internal int Linked;
            private readonly List<string> _missing = new();

            internal void AddMissing(string name, string reason) =>
                _missing.Add(name + " (" + reason + ")");

            public override string ToString()
            {
                var head = "plans=" + Plans + " linked=" + Linked + " missing=" + _missing.Count;
                return _missing.Count == 0 ? head : head + " | missing: " + string.Join("; ", _missing);
            }
        }
    }
}
#endif
