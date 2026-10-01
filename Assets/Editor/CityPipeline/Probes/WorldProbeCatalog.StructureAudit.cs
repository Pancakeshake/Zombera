#if UNITY_EDITOR
// WorldProbeCatalog.StructureAudit.cs
// WHY YOU CAN WALK INTO A HOUSE - measured the same way the fence question was. Part 1 of 2: topology.
// The measurements are in WorldProbeCatalog.StructureAudit.Measure.cs.
//
// THE REPORTED SYMPTOM. After fences were made to block ("that fixed the fences"), the next one is "other nav
// issues are being able to walk into houses".
//
// THE STRUCTURAL SUSPECT IS THE SAME ONE. StreamingNavMeshTileService.BuildNavMeshSources fed Recast the tile's
// terrain plus allowlisted tunnel floors and nothing else; the blocker pass added on 2026-09-30 fixed that for
// FENCES ONLY, because membership is a LAYER and only the fence prefab was moved onto it. Buildings were never
// added, so if the symptom is real then a building's shell is not in the NavMesh either.
//
// WHAT IS DIFFERENT ABOUT A BUILDING, and why this is not a copy of the fence fix:
//
//   1. A HOUSE HAS A DOOR. Buildings carry a StairSocket child that the placement code already treats as the
//      street-facing front door (CityBuildingStreetFacingMarker, BuildingDoorAnchor, CityDoorUtility). "Walking
//      into a house" may be the DESIGNED outcome through a doorway and a bug only through a WALL, and those two
//      need opposite fixes. Baking the shell keeps whatever opening the mesh has and walls off everything else -
//      which is the right answer IF the shell has a real opening. A single convex-hull collider over the whole
//      building has none, and baking THAT would seal the house instead.
//   2. A HOUSE IS BUILT FROM MODULES. These are assembled prefabs under Buildings_Modular_Complete with interior
//      wall and room-floor systems, so one instance can be dozens of renderers and several colliders, possibly on
//      different layers - and only the ones that should block may go on the blocker layer.
//   3. A HOUSE IS BIG. Blockers are per-collider NavMesh build sources; a fence panel is 4 m of thin box and a
//      house is a multi-storey shell. If buildings go on the blocker layer the bake gets heavier by more than the
//      fence change did, which is a cost to measure rather than discover as a stutter.
//
// SO THIS PROBE ANSWERS, BEFORE ANYTHING IS CHANGED:
//   - what a placed building actually carries (renderers, colliders, types, layers, child depth),
//   - whether a StairSocket/door anchor exists and where it is,
//   - how far the NavMesh boundary is from the building, which is the same measurement that proved the fence case
//     (far = the NavMesh runs through the building; near = something already carves it),
//   - whether that distance differs AT THE DOOR versus ON A WALL, which is what separates "cannot get in at all"
//     from "gets in through the wall".

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string StructureAuditProbe = "structure-audit";

        /// <summary>Placed building instances examined one at a time (each one is a whole house).</summary>
        private const int DefaultStructureAuditBudget = 120;

        /// <summary>Hierarchy paths printed for the buildings closest to the first container, for a hand check.</summary>
        private const int MaxStructureSamples = 6;

        /// <summary>Child names the placement code treats as the street-facing door anchor.</summary>
        private static readonly string[] DoorAnchorNames = { "StairSocket", "Door", "Entrance" };

        /// <summary>A building whose NavMesh boundary is further than this is one the NavMesh runs through.</summary>
        private const float OpenGroundEdgeDistanceMeters = 1.5f;

        /// <summary>
        ///     Container the Place Buildings stage creates per area.
        /// </summary>
        /// <remarks>
        ///     Repeated as a literal rather than referencing
        ///     <c>CityDistrictLotPlacement.PlacedBuildingsContainerName</c>: that type is <c>internal</c> to
        ///     <c>Zombera.World.City</c> and an editor probe cannot see it. If the constant is ever renamed, this
        ///     probe reports "no PlacedBuildings containers found" and says which name it looked for - a loud
        ///     failure, not a silent zero.
        /// </remarks>
        private const string PlacedBuildingsContainerName = "PlacedBuildings";

        private static EditorJobResult RunStructureAudit(int sampleBudget)
        {
            var budget = Mathf.Max(4, sampleBudget);
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                return EditorJobResult.Failure(
                    "no CityPrefabRoadNetworkBuilder in the open scene(s) - open the built World scene first.");
            }

            var report = new StringBuilder();
            report.AppendLine("scanRoot=" + builder.transform.name + " instanceBudget=" + budget);

            var topology = CollectStructureTopology(builder.transform);
            if (topology.Instances.Count == 0)
            {
                return EditorJobResult.Failure(
                    "no PlacedBuildings containers with children found under '" + builder.transform.name + "'. " +
                    "Expected CityNamedAreas/<Area_*>/PlacedBuildings from the Place Buildings stage.");
            }

            report.AppendLine("buildingsContainers=" + topology.Containers.Count
                              + " buildingInstances=" + topology.Instances.Count);

            AppendBlockerLayerMembership(report, topology);
            AppendBuildingShape(report, topology, budget);
            AppendBuildingNavMeshCoverage(report, topology, budget);

            return EditorJobResult.Success(report.ToString());
        }

        // ---------------------------------------------------------------- topology

        /// <summary>The PlacedBuildings containers under the city areas root, and their direct children.</summary>
        private sealed class StructureTopology
        {
            public readonly List<Transform> Instances = new();
            public readonly List<Transform> Containers = new();

            /// <summary>One index per container, taken in turn, so a budgeted sample covers every area.</summary>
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
        ///     Finds every 'PlacedBuildings' container under the city areas root and its DIRECT children - a direct
        ///     child is one building instance, which is the unit a house question is asked about.
        /// </summary>
        /// <remarks>
        ///     Same two-bulk-call shape as the fence audit: one GetComponentsInChildren for the containers, then
        ///     index-only access to their children. Nothing here walks the 249k objects of the scene.
        /// </remarks>
        private static StructureTopology CollectStructureTopology(Transform builderRoot)
        {
            var topology = new StructureTopology();
            var areas = builderRoot.Find("CityNamedAreas");
            if (areas == null) return topology;

            var candidates = areas.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < candidates.Length; i++)
            {
                var node = candidates[i];
                if (node == null || !string.Equals(node.name, PlacedBuildingsContainerName, System.StringComparison.Ordinal))
                {
                    continue;
                }

                topology.Containers.Add(node);

                var count = node.childCount;
                for (var c = 0; c < count; c++)
                    topology.Instances.Add(node.GetChild(c));
            }

            topology.AssignSampleOrder();
            return topology;
        }

        // ---------------------------------------------------------------- layer membership

        /// <summary>
        ///     How many building colliders are ALREADY on the blocker layer, across every instance rather than a
        ///     sample. If this is non-zero, something already opted buildings in and the audit's job changes from
        ///     "should they block" to "why is the bake not seeing them".
        /// </summary>
        private static void AppendBlockerLayerMembership(StringBuilder builder, StructureTopology topology)
        {
            builder.AppendLine();
            builder.AppendLine("[blocker layer membership, ALL instances]");

            var blockerLayer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;
            var onBlockerLayer = 0;
            var collidersTotal = 0;
            var instancesWithAnyBlockerCollider = 0;

            for (var i = 0; i < topology.Instances.Count; i++)
            {
                var instance = topology.Instances[i];
                if (instance == null) continue;

                var colliders = instance.GetComponentsInChildren<Collider>(true);
                collidersTotal += colliders.Length;

                var anyOnLayer = false;
                for (var c = 0; c < colliders.Length; c++)
                {
                    if (colliders[c] == null || colliders[c].gameObject.layer != blockerLayer) continue;

                    onBlockerLayer++;
                    anyOnLayer = true;
                }

                if (anyOnLayer) instancesWithAnyBlockerCollider++;
            }

            builder.AppendLine("  colliders=" + collidersTotal + " onBlockerLayer(" + blockerLayer + ")="
                               + onBlockerLayer + " instancesWithAnyBlockerCollider=" + instancesWithAnyBlockerCollider);
            if (onBlockerLayer == 0)
            {
                builder.AppendLine("  ZERO: no building collider is on the blocker layer, so the NavMesh bake cannot be");
                builder.AppendLine("  seeing buildings at all. That is the same gap fences had before 2026-09-30.");
            }
        }
    }
}
#endif
