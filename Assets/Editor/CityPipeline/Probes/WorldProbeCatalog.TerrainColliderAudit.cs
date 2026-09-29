#if UNITY_EDITOR
// WorldProbeCatalog.TerrainColliderAudit.cs
// WHO makes Unity log "TerrainCollider: MeshCollider is not supported on terrain at the moment.", 1107 times
// per world load?
//
// WHERE THE MESSAGE COMES FROM - established, not guessed. The literal lives in Unity.dll in the string table
// for unity\unity\Modules\TerrainPhysics\TerrainCollider.cpp, and it is a FORMAT string:
//
//     "TerrainCollider: %s is not supported on terrain at the moment."
//
// %s is a collider type name, which is why "MeshCollider is not supported" is NOT a contiguous string in the
// binary. The same translation unit carries "Physics.TerrainCollider.CreateTrees",
// "CreateTreeCollidersFromPrototypeJob", "m_EnableTreeColliders", "m_CreateTreeColliders", and the assertion
//
//     colliderType == TypeOf<BoxCollider>() || TypeOf<CapsuleCollider>() || TypeOf<SphereCollider>()
//
// i.e. the TERRAIN TREE COLLIDER path. Unity builds a physics collider for each tree instance out of the tree
// PROTOTYPE's prefab, and only box/capsule/sphere are supported - anything else (MeshCollider) draws this
// warning. 1107 also factorises as 9 x 123: nine tree prototypes in WorldNatureProfile, all of them
// PlacementMode=TerrainTree, re-warned once per terrain in the rebuilt scope.
//
// THE FIRST VERSION OF THIS PROBE WAS WRONG AND RETURNED ALL ZEROS. It classified MeshColliders found in the
// SCENE into on-a-terrain / under-a-terrain / neither, and got 0 / 0 / 66209. That is the expected result when
// the thing being looked for is a REFUSED ADD: Unity declines the MeshCollider, warns, and leaves nothing in the
// scene for a later scan to find. It also cannot see the real input, which is the tree PROTOTYPE PREFAB - an
// asset, not a scene object. That is what this version inspects instead.
//
// NOTE the earlier claim "terrain trees are ruled out, the TerrainData assets carry no tree prototypes" was
// checking authored TerrainData assets. WorldNaturePlacer.EnsureTreePrototypes assigns treePrototypes AT
// RUNTIME to the streaming terrains, so those assets were never the relevant question.
//
// WHY IT IS BOUNDED. Nothing is sampled. Terrains are enumerated once, their prototype lists are short and
// de-duplicated by prefab instance id, and colliders are read per DISTINCT prototype (single digits), not per
// tree instance (which would be millions).

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string TerrainColliderAuditProbe = "terrain-collider-audit";

        /// <summary>How many offending objects are named before the report stops listing them.</summary>
        private const int MaxAuditSamples = 10;

        private static EditorJobResult RunTerrainColliderAudit(int sampleBudget)
        {
            var builder = new StringBuilder();
            builder.AppendLine("budget=" + sampleBudget + " (no terrain sampling; colliders and prototypes only)");

            var terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var terrainColliders =
                Object.FindObjectsByType<TerrainCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var meshColliders =
                Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            builder.AppendLine();
            builder.AppendLine("[counts] terrains=" + terrains.Length
                               + " terrainColliders=" + terrainColliders.Length
                               + " meshColliders=" + meshColliders.Length);

            AppendSceneMeshColliderClassification(builder, meshColliders);
            AppendTerrainTreePrototypes(builder, terrains);
            AppendTreeColliderFlags(builder, terrainColliders);

            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     Kept as a negative control. If this ever reports a non-zero SAME-OBJECT count, the cause is scene
        ///     content after all; while it stays all-zero it confirms the cause is NOT scene MeshColliders.
        /// </summary>
        private static void AppendSceneMeshColliderClassification(StringBuilder builder, MeshCollider[] meshColliders)
        {
            var onTerrainObject = 0;
            var underTerrain = 0;
            var other = 0;
            var samples = new List<string>(MaxAuditSamples);

            for (var i = 0; i < meshColliders.Length; i++)
            {
                var collider = meshColliders[i];
                if (collider == null) continue;

                var gameObject = collider.gameObject;
                var sameObjectHasTerrain = gameObject.GetComponent<Terrain>() != null
                                           || gameObject.GetComponent<TerrainCollider>() != null;
                var ancestorTerrain = collider.GetComponentInParent<Terrain>(true) != null;

                if (sameObjectHasTerrain)
                {
                    onTerrainObject++;
                    AddAuditSample(samples, "SAME-OBJECT", gameObject);
                    continue;
                }

                if (ancestorTerrain)
                {
                    underTerrain++;
                    AddAuditSample(samples, "UNDER-TERRAIN", gameObject);
                    continue;
                }

                other++;
            }

            builder.AppendLine();
            builder.AppendLine("[scene-meshcolliders] onTerrainObject=" + onTerrainObject
                               + " underATerrain=" + underTerrain + " neither=" + other);
            builder.AppendLine("  Expected all-zero. A refused MeshCollider-add leaves nothing behind, so the"
                               + " culprit must be sought in the TREE PROTOTYPE prefabs below, not in the scene.");

            if (samples.Count == 0) return;

            builder.AppendLine("[samples]");
            for (var i = 0; i < samples.Count; i++)
                builder.AppendLine("  " + samples[i]);
        }

        /// <summary>
        ///     The actual suspect: for every DISTINCT tree prototype prefab in play, list the collider types Unity
        ///     would find on it. A MeshCollider here is the warning.
        /// </summary>
        private static void AppendTerrainTreePrototypes(StringBuilder builder, Terrain[] terrains)
        {
            var seenPrefabIds = new HashSet<int>();
            var distinct = 0;
            var withMeshCollider = 0;
            var totalInstances = 0;

            builder.AppendLine();
            builder.AppendLine("[terrain-tree prototypes]");

            for (var t = 0; t < terrains.Length; t++)
            {
                var terrain = terrains[t];
                if (terrain == null || terrain.terrainData == null) continue;

                var data = terrain.terrainData;
                totalInstances += data.treeInstanceCount;

                var prototypes = data.treePrototypes;
                if (prototypes == null) continue;

                for (var p = 0; p < prototypes.Length; p++)
                {
                    var prefab = prototypes[p]?.prefab;
                    if (prefab == null) continue;
                    if (!seenPrefabIds.Add(prefab.GetInstanceID())) continue;

                    distinct++;
                    if (DescribePrototypeColliders(builder, prefab)) withMeshCollider++;
                }
            }

            builder.AppendLine("  distinctPrototypes=" + distinct
                               + " prototypesWithMeshCollider=" + withMeshCollider
                               + " treeInstancesInScene=" + totalInstances);
            if (withMeshCollider > 0)
            {
                builder.AppendLine("  >>> " + withMeshCollider + " prototype(s) carry a MeshCollider. Unity builds"
                                   + " terrain tree colliders ONLY from box/capsule/sphere, so each of these is"
                                   + " logged once per terrain it appears on. That is the 1107.");
            }
        }

        /// <summary>Returns true when the prefab (or any child) carries a MeshCollider.</summary>
        private static bool DescribePrototypeColliders(StringBuilder builder, GameObject prefab)
        {
            var colliders = prefab.GetComponentsInChildren<Collider>(true);
            var types = new List<string>(colliders.Length);
            var hasMeshCollider = false;

            for (var i = 0; i < colliders.Length; i++)
            {
                var collider = colliders[i];
                if (collider == null) continue;

                types.Add(collider.GetType().Name);
                if (collider is MeshCollider) hasMeshCollider = true;
            }

            builder.AppendLine("  " + prefab.name
                               + " colliders=[" + (types.Count == 0 ? "none" : string.Join(",", types)) + "]"
                               + (hasMeshCollider ? "  <-- MESHCOLLIDER (unsupported on terrain)" : string.Empty));
            return hasMeshCollider;
        }

        /// <summary>
        ///     <c>m_EnableTreeColliders</c> gates the whole path, so it has to be reported: if it is false, no tree
        ///     colliders are built at all and the prototype list above is not the cause.
        /// </summary>
        private static void AppendTreeColliderFlags(StringBuilder builder, TerrainCollider[] terrainColliders)
        {
            builder.AppendLine();
            builder.AppendLine("[terrain-collider flags]");

            var enabled = 0;
            var disabled = 0;
            var unreadable = 0;

            for (var i = 0; i < terrainColliders.Length; i++)
            {
                var collider = terrainColliders[i];
                if (collider == null) continue;

                var flag = TryReadEnableTreeColliders(collider);
                if (flag == null) unreadable++;
                else if (flag.Value) enabled++;
                else disabled++;
            }

            builder.AppendLine("  m_EnableTreeColliders: true=" + enabled + " false=" + disabled
                               + " unreadable=" + unreadable);
        }

        private static bool? TryReadEnableTreeColliders(TerrainCollider collider)
        {
            try
            {
                var serialized = new SerializedObject(collider);
                var property = serialized.FindProperty("m_EnableTreeColliders");
                if (property == null) return null;
                return property.boolValue;
            }
            catch
            {
                return null;
            }
        }

        private static void AddAuditSample(List<string> samples, string kind, GameObject gameObject)
        {
            if (samples.Count >= MaxAuditSamples) return;
            samples.Add(kind + " " + HierarchyPath(gameObject.transform));
        }

        /// <summary>Scene-qualified hierarchy path, so a duplicate name is still identifiable.</summary>
        private static string HierarchyPath(Transform transform)
        {
            var builder = new StringBuilder(transform.name);
            var parent = transform.parent;
            while (parent != null)
            {
                builder.Insert(0, parent.name + "/");
                parent = parent.parent;
            }

            builder.Append(" (scene='").Append(transform.gameObject.scene.name).Append("')");
            return builder.ToString();
        }
    }
}
#endif
