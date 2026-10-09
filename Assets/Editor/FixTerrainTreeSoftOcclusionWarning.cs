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
    ///     PUBLIC, so the MCP reflection bridge can reach <see cref="QueueFix" />. Reflection only enumerates
    ///     public types and members, and an internal class here silently produced "Method not found" instead of
    ///     a permission error - which reads like a missing method rather than a visibility problem.
    ///     <para>
    ///     SOURCES COME FROM <see cref="TerrainTreePrototypeCatalog" />, not from a list here. It used to hold its
    ///     own array, which had to be kept in step with TerrainTreeSizeVariantTool's assumptions by hand.
    ///     </para>
    ///     <para>
    ///     ALSO STRIPS UNSUPPORTED TERRAIN-TREE COLLIDERS - this is the fix for the
    ///     "TerrainCollider: MeshCollider is not supported on terrain at the moment." spam (1107 lines per
    ///     world load).
    ///     </para>
    ///     <para>
    ///     ROOT CAUSE. The source prefabs below inherit a MeshCollider from their third-party bases
    ///     (SM_Tree_A/B/C.prefab in the GameReady3D NYC pack add one on a stripped child object; so, measured,
    ///     do all six SM_Pine_Tree_* / SM_Trees_* prefabs in the GameReady3D Post Apocalyptic pack). Wrapping
    ///     them produced prototype prefabs that carried that MeshCollider into every terrain tree. Unity builds a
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
    public static class FixTerrainTreeSoftOcclusionWarning
    {
        private const string PrefabFolder = "Assets/03_ThirdParty/_ZomberaFixes/TerrainTreeLods";

        // The source list lives in TerrainTreePrototypeCatalog so this generator and
        // TerrainTreeSizeVariantTool cannot disagree about which prefabs are base prototypes.
        //
        // REMOVED WITH THE CGAXIS DECISION (2026-10-08). The four entries that used to sit here - SM_Birch_A,
        // SM_Bush_A, the EasyRoads palm and the three NYC SM_Tree_A/B/C variants - are no longer generated.
        // The wilderness tree set is now the GameReady3D Post Apocalyptic pack: measured 7.6k-17.7k triangles
        // with an authored LODGroup, against 326k-2.6M triangles and no LODs for the CGAxis volumes that were
        // trialled and backed out. Palm_TerrainLod was ALSO already broken before this change - its source,
        // EasyRoads3D Scenes/Terrain Assets/Terrain Assets v3.1/Trees Ambient-Occlusion/Palm.fbx, no longer
        // exists in the project, so it was a dangling variant. Its stale prefab is left on disk untouched;
        // this generator simply stops re-creating it.
        private static TerrainTreePrototypeSource[] Trees => TerrainTreePrototypeCatalog.All();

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

        /// <summary>
        ///     Ensures the prototype carries exactly ONE LODGroup at its ROOT, reusing an inherited chain when the
        ///     source already authored one.
        /// </summary>
        /// <remarks>
        ///     WHY REUSE AND NOT WRAP. A source that already ships an LOD chain (the GameReady3D Post Apocalyptic
        ///     trees carry 3 levels at 0.25 / 0.125 / 0.01) must not also be wrapped in a second group: the outer
        ///     group's LOD0 would list the same renderers the inner group already registers, and Unity reports
        ///     "Renderer 'X_LOD0' is registered with more than one LODGroup" once per renderer per group per
        ///     terrain - measured 78 warnings from 6 prototypes.
        ///     <para>
        ///         FINDING THE INHERITED GROUP IS NOT <c>root.GetComponent&lt;LODGroup&gt;()</c>, and that mistake cost
        ///         a run. <c>PrefabUtility.InstantiatePrefab(source)</c> returns the PREFAB INSTANCE ROOT, which is a
        ///         new GameObject with the source root NESTED under it - measured, the LODGroup sits on
        ///         <c>root.transform.GetChild(0)</c>. A root-only lookup found nothing, so a second group was added
        ///         anyway. The search therefore has to descend.
        ///     </para>
        ///     <para>
        ///         The ROOT group is load bearing regardless: Unity instances a terrain tree from the prefab's own
        ///         level, and removing the root group made it report "couldn't be instanced because the prefab
        ///         contains no valid mesh renderer" - i.e. the whole forest stopped drawing. So an inherited group is
        ///         PROMOTED to the ROOT, never left nested with a second group above it.
        ///     </para>
        /// </remarks>
        private static void EnsureLodGroup(GameObject root)
        {
            var existing = FindInheritedLodGroup(root);
            if (existing != null)
            {
                PromoteLodGroupToRoot(root, existing);
                return;
            }

            var lodGroup = root.AddComponent<LODGroup>();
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

        /// <summary>The first LODGroup at or below <paramref name="root" />, or null when the source authored none.</summary>
        private static LODGroup FindInheritedLodGroup(GameObject root)
        {
            var onRoot = root.GetComponent<LODGroup>();
            if (onRoot != null)
                return onRoot;

            // Depth-first so the OUTERMOST group wins: a nested group lower down belongs to a sub-mesh, and
            // promoting that instead would drop the real cull chain.
            var groups = root.GetComponentsInChildren<LODGroup>(true);
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i] != null && groups[i].transform.parent == root.transform)
                    return groups[i];
            }

            return groups.Length > 0 ? groups[0] : null;
        }

        /// <summary>
        ///     Moves an inherited LOD chain up to the prefab root so exactly one group governs the whole tree,
        ///     then retargets its cull distance.
        /// </summary>
        /// <remarks>
        ///     The levels are COPIED, not moved: the renderer references stay valid because the renderers are not
        ///     reparented, and <c>LODGroup.SetLODs</c> accepts renderers from any descendant. The source group is
        ///     then destroyed, which is what removes the duplicate registration rather than merely hiding it.
        /// </remarks>
        private static void PromoteLodGroupToRoot(GameObject root, LODGroup inherited)
        {
            var promoted = root.GetComponent<LODGroup>();

            if (inherited == promoted)
            {
                // Already the root group - retarget its cull and KEEP the authored level chain. Copying the
                // levels here instead would collapse a 3-level chain into one full-detail level.
                ApplyCullDistance(promoted);
                return;
            }

            var source = inherited.GetLODs();

            if (promoted == null)
                promoted = root.AddComponent<LODGroup>();

            var levels = new LOD[source.Length];
            for (var i = 0; i < source.Length; i++)
                levels[i] = new LOD(source[i].screenRelativeTransitionHeight, source[i].renderers);

            promoted.SetLODs(levels);
            promoted.animateCrossFading = false;
            promoted.fadeMode = LODFadeMode.None;
            promoted.RecalculateBounds();

            Object.DestroyImmediate(inherited, true);

            ApplyCullDistance(promoted);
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
