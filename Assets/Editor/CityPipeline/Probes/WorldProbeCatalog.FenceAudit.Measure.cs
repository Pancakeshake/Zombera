#if UNITY_EDITOR
// WorldProbeCatalog.FenceAudit.Measure.cs
// The MEASUREMENTS of the fence audit. Part 2 of 2; the topology, prefab facts and bake flags are in
// WorldProbeCatalog.FenceAudit.cs, which is also where the reasoning behind each question is written down.
//
// TWO RULES THIS FILE FOLLOWS, both because the numbers here are meant to justify changing world content:
//
//   NO FENCE IS SAMPLED WITHOUT ITS GROUND. Every per-instance measurement first resolves the terrain height
//   under the instance. Without it, "is the NavMesh inside the fence" is unanswerable - a fence 3 m under the
//   surface reads exactly like a fence the NavMesh ignores.
//
//   THE DUPLICATE TEST IS INDEPENDENT OF THE PLACER. It does not re-run the placer's edge enumeration (which is
//   'internal' to Zombera.World.City and unreachable from an editor probe anyway); it looks at where the pieces
//   STANDS. Two pieces at the same spot are a duplicate whatever produced them, including a curved-lot edge whose
//   endpoints failed to snap to the same key as its neighbour's - the one case the placer's own HashSet cannot
//   catch by construction.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        // ---------------------------------------------------------------- colliders and placement

        /// <summary>
        ///     Every collider type found on the sampled fence instances, where on the instance it sits, and the
        ///     signed distance from the lowest fence bound down to the ground under it.
        /// </summary>
        private static void AppendFenceColliderPlacement(StringBuilder builder, FenceTopology topology, int budget)
        {
            builder.AppendLine();
            builder.AppendLine("[colliders on fence pieces]");

            var types = new SortedDictionary<string, int>();
            var layers = new SortedDictionary<int, int>();
            var childCounts = new SortedDictionary<int, int>();
            var distinctMeshes = new HashSet<int>();
            var enabledCount = 0;
            var disabledCount = 0;
            var triggerCount = 0;
            var nonConvex = 0;
            var unreadable = 0;
            var instancesWithNoCollider = 0;

            var sampled = 0;
            var positionMin = Vector3.zero;
            var positionMax = Vector3.zero;
            var hasPositions = false;

            var buried = 0;
            var grounded = 0;
            var floating = 0;
            var gapSum = 0f;
            var gapMin = float.MaxValue;
            var gapMax = float.MinValue;
            var grounds = new List<float>(budget);

            for (var s = 0; s < topology.SampleOrder.Count && sampled < budget; s++)
            {
                var instance = topology.Instances[topology.SampleOrder[s]];
                if (instance == null) continue;
                sampled++;

                var colliders = instance.GetComponentsInChildren<Collider>(true);
                if (colliders.Length == 0) instancesWithNoCollider++;

                childCounts[instance.childCount] =
                    childCounts.TryGetValue(instance.childCount, out var children) ? children + 1 : 1;

                for (var c = 0; c < colliders.Length; c++)
                {
                    var collider = colliders[c];
                    if (collider == null) continue;

                    var typeName = collider.GetType().Name;
                    if (collider is MeshCollider meshCollider)
                    {
                        typeName += meshCollider.convex ? "(convex)" : "(non-convex)";
                        if (!meshCollider.convex) nonConvex++;
                        if (meshCollider.sharedMesh != null)
                        {
                            distinctMeshes.Add(meshCollider.sharedMesh.GetInstanceID());
                            if (!meshCollider.sharedMesh.isReadable) unreadable++;
                        }
                    }

                    types[typeName] = types.TryGetValue(typeName, out var seenTypes) ? seenTypes + 1 : 1;
                    var layer = collider.gameObject.layer;
                    layers[layer] = layers.TryGetValue(layer, out var seenLayers) ? seenLayers + 1 : 1;

                    if (collider.enabled) enabledCount++;
                    else disabledCount++;
                    if (collider.isTrigger) triggerCount++;
                }

                var position = instance.position;
                if (!hasPositions)
                {
                    positionMin = position;
                    positionMax = position;
                    hasPositions = true;
                }
                else
                {
                    positionMin = Vector3.Min(positionMin, position);
                    positionMax = Vector3.Max(positionMax, position);
                }

                var bounds = InstanceRendererBounds(instance);
                if (!bounds.HasValue || !TryGroundHeight(position, out var groundY)) continue;

                grounds.Add(groundY);
                var gap = bounds.Value.min.y - groundY;
                gapSum += gap;
                gapMin = Mathf.Min(gapMin, gap);
                gapMax = Mathf.Max(gapMax, gap);
                if (gap < -0.25f) buried++;
                else if (gap > 0.75f) floating++;
                else grounded++;
            }

            builder.AppendLine("  sampled=" + sampled + " of " + topology.Instances.Count
                               + " | noColliderOnInstance=" + instancesWithNoCollider);
            builder.AppendLine("  colliderTypes: " + Describe(types));
            builder.AppendLine("  enabled=" + enabledCount + " disabled=" + disabledCount
                               + " trigger=" + triggerCount + " nonConvex=" + nonConvex
                               + " distinctMeshes=" + distinctMeshes.Count + " sharedMeshUnreadable=" + unreadable);
            builder.AppendLine("  collider gameObject layers: " + Describe(layers));
            builder.AppendLine("  childCountOfInstance histogram: " + Describe(childCounts));
            builder.AppendLine("  sampled positions: min=" + V3(positionMin) + " max=" + V3(positionMax)
                               + " (a y spread here is what says the fences follow the ground)");
            AppendVerticalGap(builder, gapSum, gapMin, gapMax, grounded, buried, floating, grounds);
            AppendNearestInstances(builder, topology);
        }

        private static void AppendVerticalGap(
            StringBuilder builder, float gapSum, float gapMin, float gapMax,
            int grounded, int buried, int floating, List<float> grounds)
        {
            var measured = grounded + buried + floating;
            if (measured == 0)
            {
                builder.AppendLine("  vertical gap: NOT MEASURED (no renderer bounds or no active terrain under the samples)");
                return;
            }

            builder.AppendLine("  vertical gap (lowest renderer bound - terrain height under it):"
                               + " mean=" + (gapSum / measured).ToString("F3") + "m"
                               + " min=" + gapMin.ToString("F3") + "m max=" + gapMax.ToString("F3") + "m"
                               + " | buried(<-0.25)=" + buried + " ok=" + grounded + " floating(>0.75)=" + floating);

            // The gap above is measured AT EACH FENCE, so a fence floating over a valley and a fence sunk into a
            // hill both show a normal gap if the AREA sits on one flat plane. Comparing the spread of the terrain
            // heights under the samples against the spread of the fence heights separates the two readings:
            // fenceSpread much smaller than groundSpread means the fences do NOT follow the ground.
            var groundMin = float.MaxValue;
            var groundMax = float.MinValue;
            for (var i = 0; i < grounds.Count; i++)
            {
                groundMin = Mathf.Min(groundMin, grounds[i]);
                groundMax = Mathf.Max(groundMax, grounds[i]);
            }

            builder.AppendLine("  terrain height under the samples: min=" + groundMin.ToString("F3")
                               + " max=" + groundMax.ToString("F3")
                               + " spread=" + (groundMax - groundMin).ToString("F3") + "m");
            if (buried > 0)
            {
                builder.AppendLine("  >>> a buried fence is invisible AND unreachable, which looks identical to a");
                builder.AppendLine("      missing collider from the player's seat. Fix the placement height first.");
            }
        }

        /// <summary>
        ///     Names the instances closest to the first Fences container, so one can be selected by hand in the
        ///     editor and the numbers above checked against what the Scene View shows.
        /// </summary>
        private static void AppendNearestInstances(StringBuilder builder, FenceTopology topology)
        {
            if (topology.Containers.Count == 0 || topology.Containers[0] == null) return;

            var hub = topology.Containers[0].position;
            var best = new List<(float Distance, Transform Instance)>(MaxNearestSamples + 1);
            for (var i = 0; i < topology.Instances.Count; i++)
            {
                var instance = topology.Instances[i];
                if (instance == null) continue;

                var flat = instance.position - hub;
                flat.y = 0f;
                best.Add((flat.magnitude, instance));
            }

            best.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            builder.AppendLine("  nearest to '" + topology.Containers[0].name + "' (for a hand check):");
            var shown = Mathf.Min(MaxNearestSamples, best.Count);
            for (var i = 0; i < shown; i++)
                builder.AppendLine("    " + best[i].Distance.ToString("F1") + "m  " + Neighbourhood(best[i].Instance));
        }

        // ---------------------------------------------------------------- navmesh

        /// <summary>
        ///     THE MEASUREMENT THAT ANSWERS THE REPORTED SYMPTOM. At each sampled fence centre: how far the
        ///     nearest NavMesh boundary is. Small for a fence that blocks; large for a fence standing in open
        ///     walkable ground, which is what "we walk straight through them" looks like from the data side.
        /// </summary>
        private static void AppendNavMeshCoverage(
            StringBuilder builder, FenceTopology topology, int budget, List<int> agentTypeIds)
        {
            builder.AppendLine();
            builder.AppendLine("[is the fence in the NavMesh?]");

            if (Terrain.activeTerrains == null || Terrain.activeTerrains.Length == 0)
            {
                builder.AppendLine("  SKIPPED: no active terrain in this editor session, so no fence position can be");
                builder.AppendLine("  grounded and the query would report zeroes that mean nothing.");
                return;
            }

            for (var typeIndex = 0; typeIndex < agentTypeIds.Count; typeIndex++)
            {
                var query = new NavMeshQueryFilter
                {
                    areaMask = NavMesh.AllAreas,
                    agentTypeID = agentTypeIds[typeIndex]
                };

                var sampled = 0;
                var noNavMeshNearby = 0;
                var onNavMeshAtCentre = 0;
                var edgesFound = 0;
                var openGround = 0;
                var distanceSum = 0f;
                var distanceMin = float.MaxValue;
                var distanceMax = float.MinValue;

                for (var s = 0; s < topology.SampleOrder.Count && sampled < budget; s++)
                {
                    var instance = topology.Instances[topology.SampleOrder[s]];
                    if (instance == null) continue;
                    if (!TryGroundHeight(instance.position, out var groundY)) continue;

                    sampled++;
                    var centre = new Vector3(instance.position.x, groundY + 0.1f, instance.position.z);

                    if (!NavMesh.SamplePosition(centre, out _, 2f, query))
                    {
                        noNavMeshNearby++;
                        continue;
                    }

                    onNavMeshAtCentre++;

                    if (!NavMesh.FindClosestEdge(centre, out var hit, query))
                        continue;

                    edgesFound++;
                    var distance = hit.distance;
                    distanceSum += distance;
                    distanceMin = Mathf.Min(distanceMin, distance);
                    distanceMax = Mathf.Max(distanceMax, distance);
                    if (distance > BlockingEdgeDistanceMeters) openGround++;
                }

                builder.AppendLine("  agentTypeID=" + query.agentTypeID
                                   + " sampled=" + sampled
                                   + " | noWalkableNavMeshWithin2m=" + noNavMeshNearby
                                   + " onNavMeshAtCentre=" + onNavMeshAtCentre
                                   + " edgesFound=" + edgesFound);
                if (edgesFound == 0) continue;

                builder.AppendLine("    distance from fence centre to nearest NavMesh edge:"
                                   + " mean=" + (distanceSum / edgesFound).ToString("F2") + "m"
                                   + " min=" + distanceMin.ToString("F2") + "m"
                                   + " max=" + distanceMax.ToString("F2") + "m");
                builder.AppendLine("    centres further than " + BlockingEdgeDistanceMeters
                                   + "m from any NavMesh edge (= open walkable ground): "
                                   + openGround + " of " + edgesFound);
                builder.AppendLine("    A blocking fence puts an edge AT the fence line, well under a metre. A mean at");
                builder.AppendLine("    or above " + BlockingEdgeDistanceMeters + "m means the NavMesh runs through the fence.");
            }

            var totalTriangles = NavMesh.CalculateTriangulation();
            builder.AppendLine("  navMeshTrianglesInSession="
                               + (totalTriangles.indices != null ? totalTriangles.indices.Length / 3 : 0)
                               + " vertices=" + totalTriangles.vertices.Length);
            builder.AppendLine("  If every row reports sampled=0 or edgesFound=0, no NavMesh is registered in this editor");
            builder.AppendLine("  session. Run the probe during a world session, or after the editor NavMesh bake.");
        }

        // ---------------------------------------------------------------- duplicates

        /// <summary>
        ///     Sizes the one visual-neutral fence lever left after merging and instancing were refuted: is the same
        ///     ground being fenced twice?
        /// </summary>
        /// <remarks>
        ///     Measured from the BUILT WORLD, not from the placer's logic. Two pieces standing within half a metre
        ///     of each other on the same side of a run are a duplicate, whatever produced them - which is also the
        ///     only way to see duplication the 'placedEdges' key failed to catch, e.g. because a curved edge's
        ///     endpoints did not snap to the same key as its neighbour's.
        /// </remarks>
        private static void AppendDuplicatePlacement(StringBuilder builder, FenceTopology topology)
        {
            builder.AppendLine();
            builder.AppendLine("[duplicate placement]");

            var counts = new Dictionary<(int, int), int>();
            var sampleTransforms = new Dictionary<(int, int), Transform>();
            var variants = new SortedDictionary<string, int>();

            for (var i = 0; i < topology.Instances.Count; i++)
            {
                var instance = topology.Instances[i];
                if (instance == null) continue;

                var variant = instance.name;
                variants[variant] = variants.TryGetValue(variant, out var seenVariants) ? seenVariants + 1 : 1;

                var key = PositionKey(instance.position);
                counts[key] = counts.TryGetValue(key, out var seen) ? seen + 1 : 1;
                if (!sampleTransforms.ContainsKey(key)) sampleTransforms[key] = instance;
            }

            // The collider report samples a budget, so it can only speak for what it sampled. This census covers
            // EVERY instance, which is what makes "all 51,510 now carry a box" a fact rather than an inference
            // from 240 of them.
            builder.AppendLine();
            builder.AppendLine("[prefab variants in the built scene, ALL instances]");
            builder.AppendLine("  " + Describe(variants));

            var total = 0;
            var duplicated = 0;
            var groups = 0;
            var worst = new List<(int Count, (int X, int Z) Key)>();
            foreach (var pair in counts)
            {
                total += pair.Value;
                if (pair.Value <= 1) continue;

                groups++;
                duplicated += pair.Value - 1;
                worst.Add((pair.Value, pair.Key));
            }

            builder.AppendLine("  pieceInstances=" + total + " distinctPositions(+-"
                               + DuplicatePositionSnapMeters.ToString("F1") + "m)=" + counts.Count
                               + " repeatedPositions=" + groups + " excessPieces=" + duplicated);
            if (total > 0)
            {
                builder.AppendLine("  duplicate share=" + ((float)duplicated / total).ToString("P1")
                                   + " of all pieces. Near 0% means every edge is fenced once; a large share means");
                builder.AppendLine("  the same edge is fenced from both lots and removing it removes instances.");
            }

            if (worst.Count == 0)
            {
                builder.AppendLine("  no two pieces share a snapped position - the shared-edge dedupe is working.");
                return;
            }

            worst.Sort((a, b) => b.Count.CompareTo(a.Count));
            builder.AppendLine("  worst repeated positions:");
            var shown = Mathf.Min(MaxDuplicateSamples, worst.Count);
            for (var i = 0; i < shown; i++)
            {
                var sample = sampleTransforms.TryGetValue(worst[i].Key, out var transform) ? transform : null;
                builder.AppendLine("    x" + worst[i].Count + " at "
                                   + (sample != null ? Neighbourhood(sample) : "(no sample)"));
            }
        }

        /// <summary>Snapped world XZ of a piece, ignoring height so a slope cannot hide a duplicate.</summary>
        private static (int X, int Z) PositionKey(Vector3 position) =>
            (Mathf.RoundToInt(position.x / DuplicatePositionSnapMeters),
             Mathf.RoundToInt(position.z / DuplicatePositionSnapMeters));

        // ---------------------------------------------------------------- helpers

        /// <summary>Combined world bounds of the instance's renderers, or null when it has none.</summary>
        private static Bounds? InstanceRendererBounds(Transform instance)
        {
            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return null;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            return bounds;
        }

        /// <summary>
        ///     Terrain height under a world position, by resolving the terrain that CONTAINS it.
        /// </summary>
        /// <remarks>
        ///     Walks the ACTIVE terrains rather than scanning the world: there are 144 of them, the containment
        ///     test is arithmetic on the terrain's own size, so a miss is cheap and a hit costs one interpolated
        ///     sample. Terrain.activeTerrains is the live set, which is also what the bake uses.
        /// </remarks>
        private static bool TryGroundHeight(Vector3 worldPosition, out float height)
        {
            height = 0f;
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0) return false;

            var x = worldPosition.x;
            var z = worldPosition.z;
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null) continue;

                var origin = terrain.transform.position;
                var size = terrain.terrainData.size;
                if (size.x <= 0f || size.z <= 0f) continue;
                if (x < origin.x || x > origin.x + size.x) continue;
                if (z < origin.z || z > origin.z + size.z) continue;

                height = origin.y + terrain.terrainData.GetInterpolatedHeight(
                    (x - origin.x) / size.x, (z - origin.z) / size.z);
                return true;
            }

            return false;
        }

        /// <summary>Key/value histogram as one stable-ordered line.</summary>
        private static string Describe<TKey>(SortedDictionary<TKey, int> counts)
        {
            if (counts.Count == 0) return "(none)";

            var builder = new StringBuilder();
            foreach (var pair in counts)
            {
                if (builder.Length > 0) builder.Append(", ");
                builder.Append(pair.Key).Append('=').Append(pair.Value);
            }

            return builder.ToString();
        }

        /// <summary>Area/piece names for one instance - the levels a person needs to find it in the hierarchy.</summary>
        private static string Neighbourhood(Transform instance)
        {
            var container = instance.parent;
            var area = container != null ? container.parent : null;
            return (area != null ? area.name : "?") + "/"
                   + (container != null ? container.name : "?") + "/" + instance.name
                   + " pos=" + V3(instance.position);
        }

        /// <summary>The child's own name, not its full path - enough to say WHERE a component sits.</summary>
        private static string ChildName(Transform child, Transform root) =>
            child == root ? "(root)" : child.name;

        private static string V3(Vector3 value) =>
            "(" + value.x.ToString("F2") + "," + value.y.ToString("F2") + "," + value.z.ToString("F2") + ")";
    }
}
#endif
