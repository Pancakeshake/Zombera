#if UNITY_EDITOR
// WorldProbeCatalog.FenceAudit.cs
// WHY FENCES DO NOT BLOCK - and the facts a fix has to be built on. Part 1 of 2: topology, prefab, bake flags.
// The measurements that answer the question are in WorldProbeCatalog.FenceAudit.Measure.cs.
//
// THE REPORTED SYMPTOM. "In game we are walking straight through the fences."
//
// THE STRUCTURAL SUSPECT, established by reading the bake path rather than the fence code.
// StreamingNavMeshTileService.BuildNavMeshSources (StreamingNavMeshTileService.BakeSync.cs:66) feeds Recast
// TERRAIN ONLY plus allowlisted TunnelNavFloor colliders, and 'useTileLocalTerrainSourcesOnly' is the serialized
// default. Nothing in the project calls NavMeshBuilder.CollectSources. So city fences - and buildings, and every
// prop - are absent from the NavMesh, while every unit moves by NavMeshAgent path (UnitController.MoveTo ->
// _agent.SetDestination, with _agent.updatePosition = true). Crossing a fence is the designed behaviour of that
// bake, not a collider bug. The probe MEASURES it instead of asserting it: at each sampled fence centre it
// samples the NavMesh and reports the distance to the nearest NavMesh boundary. A fence that blocks has the
// NavMesh edge right at the fence line; a fence that does not block stands in open walkable ground.
//
// THREE MORE QUESTIONS THE SAME REPORT HAS TO ANSWER, because they are the ones that would make a fix wrong:
//
//   1. THE COLLIDER IS ALREADY THERE. SM_Fence_modular_D.prefab - the third-party BASE prefab the project's
//      'SM_Fence_modular_D Variant' forks - carries a non-convex MeshCollider on its mesh child, and the variant's
//      only addition is the 150 m cull LODGroup. So "add colliders to the fences" is really "the colliders that
//      exist are invisible to navigation, and they are 51,510 non-convex mesh colliders". The probe reports the
//      collider's TYPE, count, enabled flag and where on the instance it lives, plus whether its sharedMesh is
//      readable, so a replacement can be sized from facts.
//
//   2. VERTICAL PLACEMENT. GenerateDistrictFences builds its Config at CityPrefabRoadNetworkBuilder.Districts.cs:296
//      and never sets FloorVisualHeight, so it takes the struct default of 0 instead of the value the lot pass
//      uses - while Terrain and StampInfrastructureTerrain have already run. If that puts fences below the
//      surface, they are invisible AND unreachable, which looks identical to "no collider" from the player's
//      seat. The probe reports the signed gap between the lowest renderer bound and the terrain height under
//      each sampled centre, so "buried" is a number and not a theory.
//
//   3. DUPLICATE PLACEMENT. docs/handoff-fences.md proves merging and instancing cannot reduce fence load cost,
//      so the only visual-neutral lever left is not placing the same edge twice. 'placedEdges' in
//      CityPrefabResidentialLotBuilder.Fences.cs:75 is a HashSet keyed on the SNAPPED endpoints and is shared
//      across every area of a pass, which should collapse the lot edges shared between neighbours - for rect
//      lots. Curved-lot edges come from a clipped polygon and were never verified. The probe answers it from the
//      BUILT WORLD rather than from the placer's own logic: two pieces standing at the same spot are a
//      duplicate, whatever produced them.
//
// WHY IT IS BOUNDED. The scan is over the Fence containers and their direct children, never over the whole
// 249k-object scene: the containers are found in one GetComponentsInChildren on the areas root, and each has
// index-only access to its children. Per-instance work (single-child GetComponents, one terrain height sample,
// two NavMesh queries) is done on a budgeted SAMPLE, and the budget is declared in the registry. Nothing here
// samples the terrain through a scan.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string FenceAuditProbe = "fence-audit";

        /// <summary>Fence instances examined one at a time. Geometry is measured over ALL of them; only the
        /// per-instance work that costs a query is bounded by this.</summary>
        private const int DefaultFenceAuditBudget = 240;

        /// <summary>Hierarchy paths printed for the instances closest to the hub, for a hand check.</summary>
        private const int MaxNearestSamples = 6;

        /// <summary>Snap in METRES the duplicate-position test rounds to. Half a metre is far below the ~4 m
        /// piece pitch and far above float noise on a placed transform.</summary>
        private const float DuplicatePositionSnapMeters = 0.5f;

        /// <summary>Distinct repeated positions listed before the duplicate table stops.</summary>
        private const int MaxDuplicateSamples = 8;

        /// <summary>A fence that blocks has a NavMesh edge AT the fence; anything beyond this is open ground.</summary>
        private const float BlockingEdgeDistanceMeters = 1.5f;

        private static EditorJobResult RunFenceAudit(int sampleBudget)
        {
            var budget = Mathf.Max(8, sampleBudget);
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                return EditorJobResult.Failure(
                    "no CityPrefabRoadNetworkBuilder in the open scene(s) - open the built World scene first.");
            }

            var report = new StringBuilder();
            report.AppendLine("scanRoot=" + builder.transform.name + " instanceBudget=" + budget);

            var topology = CollectFenceTopology(builder.transform);
            if (topology.Instances.Count == 0)
            {
                return EditorJobResult.Failure(
                    "no Fences containers found under '" + builder.transform.name + "'. Expected " +
                    "CityNamedAreas/<Area_*>/Fences from the GenerateFences stage. Is this the built scene?");
            }

            report.AppendLine("fenceContainers=" + topology.Containers.Count
                              + " pieceInstances=" + topology.Instances.Count
                              + " (child containers named exactly 'Fences')");

            AppendPrefabFacts(report, builder);
            var agentTypeIds = AppendServiceFlags(report);
            AppendFenceColliderPlacement(report, topology, budget);
            AppendNavMeshCoverage(report, topology, budget, agentTypeIds);
            AppendDuplicatePlacement(report, topology);

            return EditorJobResult.Success(report.ToString());
        }

        // ---------------------------------------------------------------- topology

        /// <summary>The 'Fences' containers under the city areas root, and their direct piece children.</summary>
        private sealed class FenceTopology
        {
            public readonly List<Transform> Instances = new();
            public readonly List<Transform> Containers = new();

            /// <summary>
            ///     Indices into <see cref="Instances" /> with one entry taken from each container in turn, so a
            ///     BUDGETED sample still covers every area.
            /// </summary>
            /// <remarks>
            ///     Plain list order is one container after another, so a 240-instance budget landed entirely inside
            ///     a single area - measured: every sampled fence at y=30.65 with a terrain spread of 0.000 m, which
            ///     cannot distinguish "the fences follow level ground" from "these fences are all on one plane and
            ///     so are the ones in the next area". Round-robin makes the spread across areas the thing the
            ///     report shows.
            /// </remarks>
            public readonly List<int> SampleOrder = new();

            public void AssignSampleOrder()
            {
                SampleOrder.Clear();
                SampleOrder.Capacity = Instances.Count;
                if (Containers.Count == 0) return;

                var indexStarts = new int[Containers.Count];
                var indexEnds = new int[Containers.Count];
                var cursor = 0;
                for (var c = 0; c < Containers.Count; c++)
                {
                    var count = Containers[c] != null ? Containers[c].childCount : 0;
                    indexStarts[c] = cursor;
                    cursor += count;
                    indexEnds[c] = cursor;
                }

                var next = (int[])indexStarts.Clone();
                var remaining = cursor;
                while (remaining > 0)
                {
                    for (var c = 0; c < Containers.Count && remaining > 0; c++)
                    {
                        if (next[c] >= indexEnds[c]) continue;

                        SampleOrder.Add(next[c]);
                        next[c]++;
                        remaining--;
                    }
                }
            }
        }

        /// <summary>
        ///     Finds every 'Fences' container under the city areas root and its DIRECT children.
        /// </summary>
        /// <remarks>
        ///     Two bulk calls, no world walk: one GetComponentsInChildren for the containers, then an index-only
        ///     loop over each container's children. This is the shape the content census established - the cost
        ///     scales with the number of CONTAINERS (hundreds) rather than with the 249k objects in the scene.
        /// </remarks>
        private static FenceTopology CollectFenceTopology(Transform builderRoot)
        {
            var topology = new FenceTopology();
            var areas = builderRoot.Find("CityNamedAreas");
            if (areas == null) return topology;

            var candidates = areas.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < candidates.Length; i++)
            {
                var node = candidates[i];
                if (node == null || !string.Equals(node.name, "Fences", System.StringComparison.Ordinal))
                    continue;

                topology.Containers.Add(node);

                var count = node.childCount;
                for (var c = 0; c < count; c++)
                    topology.Instances.Add(node.GetChild(c));
            }

            topology.AssignSampleOrder();
            return topology;
        }

        // ---------------------------------------------------------------- prefab

        /// <summary>
        ///     The prefab the pipeline is configured to place, and what a single PIECE is worth: the mesh's local
        ///     bounds (the sheet a box collider would be sized from), the socket span the placer actually uses to
        ///     decide how many pieces fit an edge, and the LODGroup cull threshold if one is present.
        /// </summary>
        private static void AppendPrefabFacts(StringBuilder builder, CityPrefabRoadNetworkBuilder networkBuilder)
        {
            builder.AppendLine();
            builder.AppendLine("[placed prefab]");

            var config = networkBuilder.StreetscapeConfig;
            var prefab = config != null ? config.fencePrefab : null;
            if (prefab == null)
            {
                builder.AppendLine("  streetscapeConfig.fencePrefab is NULL. Nothing to measure.");
                return;
            }

            builder.AppendLine("  prefab=" + prefab.name
                               + " asset='" + UnityEditor.AssetDatabase.GetAssetPath(prefab) + "'"
                               + " layer=" + prefab.layer);
            builder.AppendLine("  components on ROOT only: " + GetComponentsOnRootOnly(prefab));

            var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null) continue;

                var bounds = filter.sharedMesh.bounds;
                builder.AppendLine("  mesh '" + filter.sharedMesh.name + "' on '"
                                   + ChildName(filter.transform, prefab.transform)
                                   + "' verts=" + filter.sharedMesh.vertexCount
                                   + " readable=" + filter.sharedMesh.isReadable
                                   + " localBounds size=" + V3(bounds.size) + " center=" + V3(bounds.center));
            }

            var left = prefab.transform.Find("SnapSocket_Left");
            var right = prefab.transform.Find("SnapSocket_Right");
            var span = left != null && right != null
                ? Mathf.Abs(right.localPosition.x - left.localPosition.x)
                : 0f;
            builder.AppendLine("  snapSockets " + (left != null && right != null ? "present" : "MISSING")
                               + " -> pieceLength used by the placer=" + span.ToString("F3") + "m");

            var groups = prefab.GetComponentsInChildren<LODGroup>(true);
            for (var i = 0; i < groups.Length; i++)
            {
                var lods = groups[i].GetLODs();
                var thresholds = new StringBuilder();
                for (var l = 0; l < lods.Length; l++)
                    thresholds.Append(lods[l].screenRelativeTransitionHeight.ToString("F5")).Append(' ');

                builder.AppendLine("  LODGroup on '" + ChildName(groups[i].transform, prefab.transform)
                                   + "' size=" + groups[i].size.ToString("F2") + "m thresholds=["
                                   + thresholds.ToString().Trim()
                                   + "]  (a single level is the distance cull), renderers=" + lods[0].renderers.Length);
            }
        }

        /// <summary>Component type names on the prefab ROOT only, comma separated.</summary>
        private static string GetComponentsOnRootOnly(GameObject prefab)
        {
            var components = prefab.GetComponents<Component>();
            var names = new List<string>(components.Length);
            for (var i = 0; i < components.Length; i++)
                names.Add(components[i] != null ? components[i].GetType().Name : "(null)");

            return names.Count == 0 ? "none" : string.Join(", ", names);
        }

        // ---------------------------------------------------------------- bake flags

        /// <summary>
        ///     What the LIVE service would actually feed Recast. These flags are serialized per scene, so reading
        ///     them off the component in the open scene is the only way to know what THIS world bakes - a default
        ///     in source is not the same thing.
        /// </summary>
        /// <returns>The agent type ids the tiles are baked for, so the NavMesh queries use a real one.</returns>
        private static List<int> AppendServiceFlags(StringBuilder builder)
        {
            var agentTypeIds = new List<int> { 0 };

            builder.AppendLine();
            builder.AppendLine("[live NavMesh bake inputs]");

            var services = Object.FindObjectsByType<Zombera.World.StreamingNavMeshTileService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            builder.AppendLine("  StreamingNavMeshTileService count=" + (services != null ? services.Length : 0));
            if (services == null || services.Length == 0) return agentTypeIds;

            for (var i = 0; i < services.Length; i++)
            {
                var service = services[i];
                if (service == null) continue;

                var serialized = new UnityEditor.SerializedObject(service);
                AddAgentTypeId(agentTypeIds, serialized);
                builder.AppendLine("  [" + i + "] " + service.gameObject.name
                                   + ": terrainSourcesOnly=" + Bool(serialized, "useTileLocalTerrainSourcesOnly")
                                   + " tunnelFloors=" + Bool(serialized, "includeAllowlistedTunnelFloorSources")
                                   + " primaryAgentTypeOnly=" + Bool(serialized, "usePrimaryAgentTypeOnly")
                                   + " agentTypeId=" + Int(serialized, "primaryAgentTypeId")
                                   + " asyncBaking=" + Bool(serialized, "useAsyncTileBaking")
                                   + " bakedCache=" + Bool(serialized, "useBakedNavMeshCache"));
            }

            builder.AppendLine("  terrainSourcesOnly=true means fences CANNOT be in the bake: BuildNavMeshSources");
            builder.AppendLine("  returns terrain (+ allowlisted tunnel floors) and nothing else, whatever colliders exist.");
            return agentTypeIds;
        }

        private static void AddAgentTypeId(List<int> agentTypeIds, UnityEditor.SerializedObject serialized)
        {
            var property = serialized.FindProperty("primaryAgentTypeId");
            if (property == null) return;

            var value = property.intValue;
            if (!agentTypeIds.Contains(value)) agentTypeIds.Add(value);
        }

        private static string Bool(UnityEditor.SerializedObject serialized, string property)
        {
            var found = serialized.FindProperty(property);
            return found == null ? "n/a" : (found.boolValue ? "true" : "false");
        }

        private static string Int(UnityEditor.SerializedObject serialized, string property)
        {
            var found = serialized.FindProperty(property);
            return found == null ? "n/a" : found.intValue.ToString();
        }
    }
}
#endif
