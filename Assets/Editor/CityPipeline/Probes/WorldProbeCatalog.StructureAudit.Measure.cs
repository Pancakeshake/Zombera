#if UNITY_EDITOR
// WorldProbeCatalog.StructureAudit.Measure.cs
// The MEASUREMENTS of the structure audit. Part 2 of 2; topology and the reasoning are in
// WorldProbeCatalog.StructureAudit.cs.
//
// THE QUESTION THIS FILE EXISTS TO SEPARATE, because the two answers need opposite fixes:
//
//   "You can walk into a house" through its DOOR is the designed outcome, and the fix is to make the WALLS solid
//   while leaving the opening open. That works if the shell the bake sees has a real opening in it.
//
//   "You can walk into a house" through a WALL means nothing about the building is in the NavMesh at all, and the
//   fix is the same layer change fences got.
//
// The distinguishing measurement is the NavMesh boundary distance AT THE DOOR ANCHOR against the same distance AT
// A WALL. If the bake is sealing a house, the door anchor sits far from any NavMesh edge; if the house is absent
// from the bake, both are far. If walls block and the door is open, the door is near an edge and the wall is too.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        // ---------------------------------------------------------------- shape

        /// <summary>
        ///     What one placed building is made of: renderer and collider counts, the collider TYPES (a convex hull
        ///     over the whole shell has no doorway in it and would seal the house), the layers those colliders are
        ///     on, the footprint, and whether a door anchor was found.
        /// </summary>
        private static void AppendBuildingShape(StringBuilder builder, StructureTopology topology, int budget)
        {
            builder.AppendLine();
            builder.AppendLine("[what a placed building carries]");

            var colliderTypes = new SortedDictionary<string, int>();
            var colliderLayers = new SortedDictionary<int, int>();
            var rendererCounts = new SortedDictionary<int, int>();
            var directChildCounts = new SortedDictionary<int, int>();

            var sampled = 0;
            var instancesWithNoCollider = 0;
            var instancesWithDoorAnchor = 0;
            var convexCoveringColliders = 0;
            var multiMaterialRenderers = 0;
            var totalRenderers = 0;
            var footprintSum = 0f;
            var heightSum = 0f;
            var footprintMin = float.MaxValue;
            var footprintMax = float.MinValue;
            var doorSamples = new StringBuilder();

            for (var s = 0; s < topology.SampleOrder.Count && sampled < budget; s++)
            {
                var instance = topology.Instances[topology.SampleOrder[s]];
                if (instance == null) continue;
                sampled++;

                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                var colliders = instance.GetComponentsInChildren<Collider>(true);
                totalRenderers += renderers.Length;
                rendererCounts[renderers.Length] =
                    rendererCounts.TryGetValue(renderers.Length, out var seen) ? seen + 1 : 1;
                directChildCounts[instance.childCount] =
                    directChildCounts.TryGetValue(instance.childCount, out var seenChildren) ? seenChildren + 1 : 1;

                for (var r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] != null && renderers[r].sharedMaterials != null &&
                        renderers[r].sharedMaterials.Length > 1)
                    {
                        multiMaterialRenderers++;
                    }
                }

                if (colliders.Length == 0) instancesWithNoCollider++;

                for (var c = 0; c < colliders.Length; c++)
                {
                    var collider = colliders[c];
                    if (collider == null) continue;

                    var typeName = collider.GetType().Name;
                    if (collider is MeshCollider meshCollider && meshCollider.convex) typeName += "(convex)";
                    colliderTypes[typeName] = colliderTypes.TryGetValue(typeName, out var seenType) ? seenType + 1 : 1;

                    var layer = collider.gameObject.layer;
                    colliderLayers[layer] = colliderLayers.TryGetValue(layer, out var seenLayer) ? seenLayer + 1 : 1;

                    // A convex hull over a whole shell closes the doorway, so it is the shape that would turn
                    // "cannot walk through the wall" into "cannot get in at all".
                    if (collider is MeshCollider { convex: true } || collider is BoxCollider or CapsuleCollider or SphereCollider)
                    {
                        if (CoversMostOfTheBuilding(collider, renderers)) convexCoveringColliders++;
                    }
                }

                var bounds = InstanceBounds(renderers);
                if (bounds.HasValue)
                {
                    var footprint = Mathf.Max(bounds.Value.size.x, bounds.Value.size.z);
                    footprintSum += footprint;
                    heightSum += bounds.Value.size.y;
                    footprintMin = Mathf.Min(footprintMin, footprint);
                    footprintMax = Mathf.Max(footprintMax, footprint);
                }

                var door = FindDoorAnchor(instance);
                if (door != null)
                {
                    instancesWithDoorAnchor++;
                    if (doorSamples.Length < 400)
                    {
                        doorSamples.Append("    doorAnchor '").Append(door.name).Append("' at ")
                            .Append(V3(door.position)).Append(" on ").Append(BuildingIn(instance)).AppendLine();
                    }
                }
            }

            builder.AppendLine("  sampled=" + sampled + " of " + topology.Instances.Count
                               + " | noColliderOnInstance=" + instancesWithNoCollider);
            builder.AppendLine("  totalRenderers=" + totalRenderers
                               + " multiMaterialRenderers=" + multiMaterialRenderers
                               + " (multi-material renderers cannot be merged or instanced as one draw)");
            builder.AppendLine("  renderers per building: " + Describe(rendererCounts));
            builder.AppendLine("  directChildren per building: " + Describe(directChildCounts));
            builder.AppendLine("  colliderTypes: " + Describe(colliderTypes));
            builder.AppendLine("  collider layers: " + Describe(colliderLayers));
            builder.AppendLine("  colliders covering most of the building (would seal a doorway): "
                               + convexCoveringColliders);
            builder.AppendLine("  instances with a door anchor (" + string.Join("/", DoorAnchorNames) + "): "
                               + instancesWithDoorAnchor + " of " + sampled);

            if (sampled > 0)
            {
                builder.AppendLine("  footprint (larger of X/Z): mean=" + (footprintSum / sampled).ToString("F2")
                                   + "m min=" + footprintMin.ToString("F2") + "m max=" + footprintMax.ToString("F2")
                                   + "m | mean height=" + (heightSum / sampled).ToString("F2") + "m");
            }

            if (doorSamples.Length > 0)
            {
                builder.AppendLine("  door anchors seen:");
                builder.Append(doorSamples);
            }
        }

        // ---------------------------------------------------------------- navmesh

        /// <summary>
        ///     THE MEASUREMENT THAT SEPARATES THE TWO READINGS. At each sampled building: the distance from the
        ///     building's centre and from wall points to the nearest NavMesh boundary. Both far means the NavMesh
        ///     runs through the building; both near means it already blocks and the symptom is about the DOOR.
        /// </summary>
        private static void AppendBuildingNavMeshCoverage(
            StringBuilder builder, StructureTopology topology, int budget)
        {
            builder.AppendLine();
            builder.AppendLine("[is the building in the NavMesh?]");

            if (Terrain.activeTerrains == null || Terrain.activeTerrains.Length == 0)
            {
                builder.AppendLine("  SKIPPED: no active terrain in this editor session, so no building can be grounded");
                builder.AppendLine("  and the query would report zeroes that mean nothing.");
                return;
            }

            var query = new NavMeshQueryFilter
            {
                areaMask = NavMesh.AllAreas,
                agentTypeID = ResolvePrimaryAgentTypeIdFromScene()
            };

            var sampled = 0;
            var noNavMeshNearby = 0;
            var centreEdges = 0;
            var wallEdges = 0;
            var centreOpen = 0;
            var wallOpen = 0;
            var centreSum = 0f;
            var wallSum = 0f;
            var centreMin = float.MaxValue;
            var centreMax = float.MinValue;

            for (var s = 0; s < topology.SampleOrder.Count && sampled < budget; s++)
            {
                var instance = topology.Instances[topology.SampleOrder[s]];
                if (instance == null) continue;

                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                var bounds = InstanceBounds(renderers);
                if (!bounds.HasValue) continue;

                var centre = bounds.Value.center;
                if (!NavMesh.SamplePosition(centre, out _, 4f, query))
                {
                    noNavMeshNearby++;
                    continue;
                }

                sampled++;

                // The centre is INSIDE the building, so a NavMesh polygon there is already the answer: the bake
                // put walkable ground where a wall should be.
                if (NavMesh.FindClosestEdge(centre, out var centreHit, query))
                {
                    centreEdges++;
                    centreSum += centreHit.distance;
                    centreMin = Mathf.Min(centreMin, centreHit.distance);
                    centreMax = Mathf.Max(centreMax, centreHit.distance);
                    if (centreHit.distance > OpenGroundEdgeDistanceMeters) centreOpen++;
                }

                // One wall point, on the side nearest the road so it is a real approach rather than the back of
                // the plot: the door anchor when there is one, else the bounds edge nearest the instance origin.
                var probePoint = ResolveWallProbePoint(instance, bounds.Value);
                if (!NavMesh.SamplePosition(probePoint, out _, 2f, query)) continue;
                if (!NavMesh.FindClosestEdge(probePoint, out var wallHit, query)) continue;

                wallEdges++;
                wallSum += wallHit.distance;
                if (wallHit.distance > OpenGroundEdgeDistanceMeters) wallOpen++;
            }

            builder.AppendLine("  agentTypeID=" + query.agentTypeID + " sampled=" + sampled
                               + " | noWalkableNavMeshWithin4mOfCentre=" + noNavMeshNearby);
            if (centreEdges > 0)
            {
                builder.AppendLine("  CENTRE (inside the building): edgesFound=" + centreEdges
                                   + " meanDistToNavMeshEdge=" + (centreSum / centreEdges).ToString("F2") + "m"
                                   + " min=" + centreMin.ToString("F2") + "m max=" + centreMax.ToString("F2") + "m"
                                   + " | openGround=" + centreOpen + " of " + centreEdges);
                builder.AppendLine("    A building the NavMesh respects has NO walkable polygon inside it, so the centre");
                builder.AppendLine("    should not sample at all. A large openGround share means the NavMesh runs");
                builder.AppendLine("    straight through the house.");
            }

            if (wallEdges > 0)
            {
                builder.AppendLine("  WALL PROBE (nearest approach side): edgesFound=" + wallEdges
                                   + " meanDistToNavMeshEdge=" + (wallSum / wallEdges).ToString("F2") + "m"
                                   + " | farFromAnyEdge=" + wallOpen + " of " + wallEdges);
            }

            var totalTriangles = NavMesh.CalculateTriangulation();
            builder.AppendLine("  navMeshTrianglesInSession="
                               + (totalTriangles.indices != null ? totalTriangles.indices.Length / 3 : 0));
            builder.AppendLine("  If every row reports sampled=0, no NavMesh is registered in this editor session.");
        }

        /// <summary>The agent type the live service bakes for, so the query uses an id that exists.</summary>
        private static int ResolvePrimaryAgentTypeIdFromScene()
        {
            var services = Object.FindObjectsByType<Zombera.World.StreamingNavMeshTileService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (services == null || services.Length == 0) return 0;

            var serialized = new UnityEditor.SerializedObject(services[0]);
            var property = serialized.FindProperty("primaryAgentTypeId");
            return property != null ? property.intValue : 0;
        }

        /// <summary>
        ///     Where to probe the wall from: on the side of the building that the road and the door are on. The door
        ///     anchor is that side by construction (the placement code faces it at the street); without one, the
        ///     bounds edge nearest the instance origin is used, which is the plot the building sits on.
        /// </summary>
        private static Vector3 ResolveWallProbePoint(Transform instance, Bounds bounds)
        {
            var door = FindDoorAnchor(instance);
            if (door != null)
            {
                var from = bounds.center;
                var to = door.position;
                from.y = to.y;
                return Vector3.Lerp(from, to, 0.75f);
            }

            var origin = instance.position;
            var delta = bounds.center - origin;
            delta.y = 0f;
            if (delta.sqrMagnitude < 0.01f) delta = Vector3.forward;

            var direction = delta.normalized;
            var extents = bounds.extents;
            var reach = Mathf.Abs(direction.x) * extents.x + Mathf.Abs(direction.z) * extents.z;
            return new Vector3(bounds.center.x + direction.x * reach, bounds.center.y, bounds.center.z + direction.z * reach);
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>The street-facing door anchor on a placed building, or null.</summary>
        private static Transform FindDoorAnchor(Transform instance)
        {
            var transforms = instance.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
            {
                var candidate = transforms[i];
                if (candidate == null || candidate == instance) continue;

                for (var n = 0; n < DoorAnchorNames.Length; n++)
                {
                    if (candidate.name.StartsWith(DoorAnchorNames[n], System.StringComparison.OrdinalIgnoreCase))
                        return candidate;
                }
            }

            return null;
        }

        /// <summary>
        ///     True when a collider's world bounds cover most of the building's own bounds - the shape that would
        ///     seal a doorway if it were baked.
        /// </summary>
        private static bool CoversMostOfTheBuilding(Collider collider, Renderer[] renderers)
        {
            var building = InstanceBounds(renderers);
            if (!building.HasValue) return false;

            var shape = collider.bounds;
            var buildingVolume = building.Value.size.x * building.Value.size.y * building.Value.size.z;
            var shapeVolume = shape.size.x * shape.size.y * shape.size.z;
            return buildingVolume > 0.01f && shapeVolume / buildingVolume > 0.6f;
        }

        /// <summary>Combined world bounds of a set of renderers, or null when there are none.</summary>
        private static Bounds? InstanceBounds(Renderer[] renderers)
        {
            if (renderers == null || renderers.Length == 0) return null;

            var found = false;
            var bounds = default(Bounds);
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;

                if (!found)
                {
                    bounds = renderers[i].bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
            }

            return found ? bounds : null;
        }

        /// <summary>
        ///     Area/building names for one instance - the levels a person needs to find it in the hierarchy.
        /// </summary>
        /// <remarks>
        ///     Named apart from the fence audit's equivalent because both live in the same partial class: a shared
        ///     name is a compile error, and this one is a building rather than a fence piece.
        /// </remarks>
        private static string BuildingIn(Transform instance)
        {
            var container = instance.parent;
            var area = container != null ? container.parent : null;
            return (area != null ? area.name : "?") + "/"
                   + (container != null ? container.name : "?") + "/" + instance.name;
        }
    }
}
#endif
