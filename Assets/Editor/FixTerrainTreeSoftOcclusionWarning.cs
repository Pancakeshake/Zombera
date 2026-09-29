#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    /// URP-safe fix for Terrain Soft Occlusion warnings on third-party sample trees.
    /// Soft Occlusion shaders are Built-in-only (pink in URP); Terrain skips that path when the
    /// tree prefab has an LODGroup, so we wrap the models and retarget TerrainData prototypes.
    /// </summary>
    /// <remarks>
    ///     ALSO STRIPS UNSUPPORTED TERRAIN-TREE COLLIDERS - this is the fix for the
    ///     "TerrainCollider: MeshCollider is not supported on terrain at the moment." spam (1107 lines per
    ///     world load).
    ///     <para>
    ///     ROOT CAUSE. The source prefabs below inherit a MeshCollider from their third-party bases
    ///     (SM_Tree_A/B/C.prefab in the GameReady3D NYC pack add one on a stripped child object). Wrapping them
    ///     produced prototype prefabs that carried that MeshCollider into every terrain tree. Unity builds a
    ///     physics collider per tree INSTANCE out of the tree PROTOTYPE's collider, and
    ///     unity\unity\Modules\TerrainPhysics\TerrainCollider.cpp only supports box/capsule/sphere:
    ///     <c>colliderType == TypeOf&lt;BoxCollider&gt;() || TypeOf&lt;CapsuleCollider&gt;() || TypeOf&lt;SphereCollider&gt;()</c>.
    ///     Anything else draws the warning once per prototype per terrain. 9 prototypes x 123 terrains = 1107.
    ///     </para>
    ///     <para>
    ///     WHY STRIPPING IS BEHAVIOUR-NEUTRAL. Unity REFUSES the MeshCollider, so today the trees get no
    ///     collider at all - the warning is the sound of a collider that is never built. Removing the
    ///     unsupported component therefore cannot remove collision that exists. If solid trees are ever wanted,
    ///     the fix is to add a CapsuleCollider here (supported) rather than to restore the MeshCollider.
    ///     </para>
    ///     <para>
    ///     This tool ALWAYS regenerates from the source rather than reusing existing prefab contents, so a run
    ///     is deterministic and the removal is re-applied every time - it cannot drift back.
    ///     </para>
    /// </remarks>
    internal static class FixTerrainTreeSoftOcclusionWarning
    {
        private const string PrefabFolder = "Assets/03_ThirdParty/_ZomberaFixes/TerrainTreeLods";

        private static readonly (string SourcePath, string PrefabName)[] Trees =
        {
            (
                "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/Models/Stylized Nature/Models/SM_Birch_A.fbx",
                "SM_Birch_A_TerrainLod"
            ),
            (
                "Assets/03_ThirdParty/Mind Code Interactive/Easy Build System/Packages/Samples/Shared/Art/Models/Stylized Nature/Models/SM_Bush_A.fbx",
                "SM_Bush_A_TerrainLod"
            ),
            (
                "Assets/03_ThirdParty/EasyRoads3D Scenes/Terrain Assets/Terrain Assets v3.1/Trees Ambient-Occlusion/Palm.fbx",
                "Palm_TerrainLod"
            ),
            (
                "Assets/02_Shared/Prefabs/Props/Nature/SM_Tree_A Variant.prefab",
                "SM_Tree_A_TerrainLod"
            ),
            (
                "Assets/02_Shared/Prefabs/Props/Nature/SM_Tree_B  Variant.prefab",
                "SM_Tree_B_TerrainLod"
            ),
            (
                "Assets/02_Shared/Prefabs/Props/Nature/SM_Tree_C Variant.prefab",
                "SM_Tree_C_TerrainLod"
            )
        };

        private const string NatureProfilePath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/WorldNatureProfile.asset";

        /// <summary>
        ///     Queues the fix and returns immediately. Marshalable by the MCP reflection tool, and safe to call
        ///     from one: the work runs later on <c>EditorApplication.update</c>, so no MCP request is in flight
        ///     while AssetDatabase.SaveAssets runs and the client cannot time out and re-execute it ~10x.
        /// </summary>
        public static string QueueFix()
        {
            if (EditorJobQueue.TryBegin("fix:terrain-tree-colliders", RunJob, out var error))
                return "QUEUED terrain tree collider fix -> artifacts/jobs/last-job.txt";

            return "REFUSED: " + error;
        }

        private static EditorJobResult RunJob()
        {
            var stripped = RebuildPrototypePrefabs(out var built, out var warnings);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            var details =
                "prototypePrefabsRebuilt=" + built + "\n" +
                "meshCollidersStripped=" + stripped + "\n" +
                (string.IsNullOrEmpty(warnings) ? string.Empty : "warnings=" + warnings + "\n") +
                "\n[verification - MeshCollider count on each prefab the nature profile actually uses]\n" +
                VerifyProfilePrototypes();

            return EditorJobResult.Success(details);
        }

        /// <summary>
        ///     Re-loads every prefab the nature profile points at and counts MeshColliders that remain, INCLUDING
        ///     inherited ones. This is the check that matters: the prototype prefabs are VARIANTS, so their own YAML
        ///     never mentions the inherited MeshCollider and a file-level grep would report a false clean bill of
        ///     health. Only loading the composed prefab sees it.
        /// </summary>
        private static string VerifyProfilePrototypes()
        {
            var details = new System.Text.StringBuilder();
            var remaining = 0;
            var checkedCount = 0;

            var profile = AssetDatabase.LoadAssetAtPath<Zombera.World.CityPipeline.WorldBuilder.WorldNatureProfile>(
                NatureProfilePath);
            if (profile == null) return "  verification skipped: nature profile not found\n";

            var so = new SerializedObject(profile);
            var entries = so.FindProperty("entries");
            if (entries == null || !entries.isArray) return "  verification skipped: no entries array\n";

            for (var i = 0; i < entries.arraySize; i++)
            {
                var prefabProp = entries.GetArrayElementAtIndex(i).FindPropertyRelative("Prefab");
                var prefab = prefabProp?.objectReferenceValue as GameObject;
                if (prefab == null) continue;

                var path = AssetDatabase.GetAssetPath(prefab);
                var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (loaded == null) continue;

                var count = loaded.GetComponentsInChildren<MeshCollider>(true).Length;
                remaining += count;
                checkedCount++;
                details.AppendLine("  " + prefab.name + " meshColliders=" + count + (count > 0 ? "  <-- STILL BAD" : "  ok"));
            }

            details.AppendLine("  checked=" + checkedCount + " prototypesStillCarryingAMeshCollider=" + remaining);
            return details.ToString();
        }

        [MenuItem("Zombera/Fixes/Fix Terrain Tree Soft Occlusion Warnings")]
        private static void RunMenu()
        {
            var status = QueueFix();
            if (status.StartsWith("REFUSED")) Debug.LogError("[FixTerrainTreeSoftOcclusion] " + status);
            else Debug.Log("[FixTerrainTreeSoftOcclusion] " + status);
        }

        /// <summary>Regenerates every prototype prefab from source. Returns how many colliders were stripped.</summary>
        private static int RebuildPrototypePrefabs(out int built, out string warnings)
        {
            EnsureFolders();

            var stripped = 0;
            built = 0;
            warnings = string.Empty;

            var prefabBySource = new Dictionary<string, GameObject>();
            foreach (var (sourcePath, prefabName) in Trees)
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
                if (source == null)
                {
                    warnings += "missingSource=" + sourcePath + ";";
                    continue;
                }

                // Instantiate from SOURCE every time rather than reusing saved contents: the saved prefab is a
                // variant, and reusing it would make the MeshCollider removal depend on whatever state the
                // variant happened to be in. Rebuilding from source makes the output a pure function of the input.
                var root = (GameObject)PrefabUtility.InstantiatePrefab(source);
                if (root == null)
                {
                    warnings += "instantiateFailed=" + sourcePath + ";";
                    continue;
                }

                root.name = prefabName;
                stripped += TerrainTreeColliderSanitizer.StripUnsupportedColliders(root);
                EnsureLodGroup(root);

                var prefabPath = $"{PrefabFolder}/{prefabName}.prefab";
                var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Object.DestroyImmediate(root);
                prefabBySource[sourcePath] = saved;
                built++;
            }

            RetargetTerrainDataPrototypes(prefabBySource);
            RetargetWorldNatureProfile(prefabBySource);
            return stripped;
        }

        private static void RetargetTerrainDataPrototypes(Dictionary<string, GameObject> prefabBySource)
        {
            var updatedTerrains = 0;
            var updatedProtos = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:TerrainData"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var terrainData = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
                if (terrainData?.treePrototypes == null || terrainData.treePrototypes.Length == 0)
                    continue;

                var prototypes = terrainData.treePrototypes;
                var updated = RetargetPrototypePrefabs(prototypes, prefabBySource);
                if (updated <= 0)
                    continue;

                terrainData.treePrototypes = prototypes;
                EditorUtility.SetDirty(terrainData);
                updatedTerrains++;
                updatedProtos += updated;
            }

            Debug.Log(
                $"[FixTerrainTreeSoftOcclusion] Updated {updatedProtos} prototype(s) on {updatedTerrains} TerrainData asset(s).");
        }

        /// <summary>Retargets matching tree prototypes in place; returns how many entries changed.</summary>
        private static int RetargetPrototypePrefabs(
            TreePrototype[] prototypes,
            Dictionary<string, GameObject> prefabBySource)
        {
            var updated = 0;
            for (var i = 0; i < prototypes.Length; i++)
            {
                var prefab = prototypes[i].prefab;
                if (prefab == null)
                    continue;

                var sourcePath = AssetDatabase.GetAssetPath(prefab);
                if (!prefabBySource.TryGetValue(sourcePath, out var lodPrefab))
                    continue;
                if (prototypes[i].prefab == lodPrefab)
                    continue;

                prototypes[i].prefab = lodPrefab;
                updated++;
            }

            return updated;
        }

        private static void RetargetWorldNatureProfile(Dictionary<string, GameObject> prefabBySource)
        {
            var profile = AssetDatabase.LoadAssetAtPath<Zombera.World.CityPipeline.WorldBuilder.WorldNatureProfile>(
                NatureProfilePath);
            if (profile == null)
            {
                Debug.LogWarning($"[FixTerrainTreeSoftOcclusion] Missing nature profile: {NatureProfilePath}");
                return;
            }

            var so = new SerializedObject(profile);
            var entries = so.FindProperty("entries");
            if (entries == null || !entries.isArray)
                return;

            var updated = 0;
            for (var i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                var prefabProp = entry.FindPropertyRelative("Prefab");
                if (prefabProp == null)
                    continue;

                var current = prefabProp.objectReferenceValue as GameObject;
                if (current == null)
                    continue;

                var sourcePath = AssetDatabase.GetAssetPath(current);
                if (!prefabBySource.TryGetValue(sourcePath, out var lodPrefab))
                    continue;
                if (current == lodPrefab)
                    continue;

                prefabProp.objectReferenceValue = lodPrefab;
                updated++;
            }

            if (updated <= 0)
                return;

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(profile);
            Debug.Log($"[FixTerrainTreeSoftOcclusion] Retargeted {updated} WorldNatureProfile entry prefab(s).");
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/03_ThirdParty/_ZomberaFixes"))
                AssetDatabase.CreateFolder("Assets/03_ThirdParty", "_ZomberaFixes");
            if (!AssetDatabase.IsValidFolder(PrefabFolder))
                AssetDatabase.CreateFolder("Assets/03_ThirdParty/_ZomberaFixes", "TerrainTreeLods");
        }

        private static void EnsureLodGroup(GameObject root)
        {
            var lodGroup = root.GetComponent<LODGroup>();
            if (lodGroup == null)
                lodGroup = root.AddComponent<LODGroup>();

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0)
                return;

            lodGroup.SetLODs(new[]
            {
                new LOD(0.3f, renderers),
                new LOD(0.01f, System.Array.Empty<Renderer>())
            });
            lodGroup.RecalculateBounds();
            ApplyCullDistance(lodGroup);
        }

        /// <summary>
        ///     Resolves the LAST LOD threshold in metres, because for a Terrain tree that number IS the draw
        ///     distance.
        /// </summary>
        /// <remarks>
        ///     The <c>0.01</c> written by <see cref="EnsureLodGroup"/> is a placeholder, not a cull distance: on a
        ///     5.75 m tree it works out at roughly 1 km, which is why the wilderness forest used to vanish just
        ///     past the city. This tool REGENERATES the prototypes from source, so if it left the placeholder it
        ///     would silently undo the cull pass and the forest would disappear again - measured, after the first
        ///     run of this fix reset three prototypes to 0.01. CitySmallPropCullTool owns the distance; this calls
        ///     its resolver rather than restating the number, and the identical shape is used by
        ///     TerrainTreeSizeVariantTool.RebuildCullThreshold so base and size classes cull consistently.
        /// </remarks>
        private static void ApplyCullDistance(LODGroup lodGroup)
        {
            var lods = lodGroup.GetLODs();
            if (lods.Length == 0) return;

            var lastIndex = lods.Length - 1;
            var threshold = CitySmallPropCullTool.ResolveCullThreshold(
                lodGroup.size, CitySmallPropCullTool.TerrainTreeCullMeters);
            if (lastIndex > 0 && threshold >= lods[lastIndex - 1].screenRelativeTransitionHeight)
                threshold = lods[lastIndex - 1].screenRelativeTransitionHeight * 0.95f;

            lods[lastIndex].screenRelativeTransitionHeight = threshold;
            lodGroup.SetLODs(lods);
            lodGroup.RecalculateBounds();
        }
    }
}
#endif
