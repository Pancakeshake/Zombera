#if UNITY_EDITOR
// WorldProbeCatalog.ContentCensus.cs
// How MUCH content a completed build actually left in the scene.
//
// WHY THIS EXISTS. Per-stage milliseconds say what a stage COST; they cannot say whether a fast stage
// was fast because it did little work, or because it did nothing. Measured on the seed-1 Large build:
// GenerateRoadMarkings costs 6 ms and placed nothing at all ("No junction markings placed"), while
// GenerateParkedCars costs 2.7 s and placed 1648 cars - the same "fast" reading, two entirely
// different meanings. The census is what separates them.
//
// WHY BULK NATIVE CALLS AND A SHALLOW SEARCH. The scene holds ~200k renderers. A per-node managed walk
// calling GetComponent on each is the unbounded scan this catalogue exists to forbid, so every
// container is counted with ONE GetComponentsInChildren<T>(true) - the work scales with the number of
// CONTAINERS (tens), not objects. Container names are matched by a DEPTH-LIMITED search: a build
// parents its families directly under the road content root or the builder, so a full-scene BFS spent
// 200k nodes to find what four levels reach in a few hundred.
//
// WHY THE FAMILIES ARE FOLDED BEFORE THE TOTAL. The whole-root row is the biggest by two orders of
// magnitude; folded first it consumed the entire renderer budget and every family row reported
// renderers=0 while still reporting its colliders - a row that looks like "nothing was placed". The
// budget is global and ordered, so the rows the probe exists for are always complete.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string ContentCensusProbe = "world-content-census";

        /// <summary>
        ///     Container names a build creates. Counted by name so a family that placed 0 is visible as a
        ///     0 rather than as an absent row.
        /// </summary>
        private static readonly string[] FamilyContainers =
        {
            "ParkedCars",
            "StreetFurniture",
            "StreetSigns",
            "TrafficLights",
            "PowerLines",
            "PlacedBuildings",
            "ResidentialLots",
            "DistrictLots",
            "CityNamedAreas",
            "NatureRoot"
        };

        /// <summary>Depth the container-name search will descend. Containers are near the top by design.</summary>
        private const int SearchDepth = 4;

        /// <summary>Node cap for the container-name search alone; separate from the renderer budget.</summary>
        private const int SearchNodeBudget = 20000;

        private sealed class CensusTally
        {
            public int Renderers;
            public int MeshRenderers;
            public int SkinnedMeshRenderers;
            public int Colliders;
            public int LodGroups;
            public int Lights;
            public bool RenderersTruncated;
            public readonly HashSet<int> Meshes = new();
            public readonly HashSet<int> Materials = new();

            /// <summary>Folds at most <paramref name="limit" /> renderers, so one huge container cannot
            /// starve the rest. Distinct sets are bounded by the same limit.</summary>
            public void Fold(Renderer[] renderers, int limit)
            {
                if (renderers == null)
                    return;

                if (renderers.Length > limit)
                    RenderersTruncated = true;

                var capped = Mathf.Min(renderers.Length, limit);
                for (var i = 0; i < capped; i++)
                {
                    var renderer = renderers[i];
                    if (renderer == null)
                        continue;

                    Renderers++;
                    if (renderer is SkinnedMeshRenderer)
                        SkinnedMeshRenderers++;
                    else
                        MeshRenderers++;

                    if (renderer is MeshRenderer meshRenderer)
                    {
                        var filter = meshRenderer.GetComponent<MeshFilter>();
                        if (filter != null && filter.sharedMesh != null)
                            Meshes.Add(filter.sharedMesh.GetInstanceID());
                    }

                    var materials = renderer.sharedMaterials;
                    if (materials == null)
                        continue;

                    for (var m = 0; m < materials.Length; m++)
                        if (materials[m] != null)
                            Materials.Add(materials[m].GetInstanceID());
                }
            }
        }

        private static EditorJobResult RunContentCensus(int sampleBudget)
        {
            var budget = Mathf.Max(1000, sampleBudget);
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                return EditorJobResult.Failure(
                    "no CityPrefabRoadNetworkBuilder in the open scene(s) - build the world first.");
            }

            var scanRoot = builder.transform;
            var report = new StringBuilder();
            report.AppendLine("scanRoot=" + scanRoot.name + " budget=" + budget);

            var (families, nodes) = CollectFamilies(scanRoot);
            report.AppendLine("familiesFound=" + families.Count + " searchNodes=" + nodes);
            report.AppendLine();
            report.AppendLine("family | renderers(+trunc) | distinctMeshes | distinctMaterials | colliders | lodGroups | lights");

            var remaining = budget;
            for (var i = 0; i < families.Count; i++)
            {
                var tally = new CensusTally();
                Fold(families[i], tally, ref remaining);
                report.AppendLine(Describe(families[i].name, tally));
            }

            // The whole root LAST, and it IS the TOTAL: the family rows above are a sub-breakdown of it,
            // so adding them to it would double-count. Folding the root first is what starved every family
            // row on the first version of this probe - it is the largest row by two orders of magnitude.
            var total = new CensusTally();
            Fold(scanRoot, total, ref remaining);
            report.AppendLine();
            report.AppendLine(Describe("TOTAL (whole root " + scanRoot.name + ")", total));
            report.AppendLine("TOTAL | renderers=" + total.Renderers +
                              " (mesh=" + total.MeshRenderers + " skinned=" + total.SkinnedMeshRenderers + ")" +
                              " distinctMeshes=" + total.Meshes.Count +
                              " distinctMaterials=" + total.Materials.Count +
                              " colliders=" + total.Colliders +
                              " lodGroups=" + total.LodGroups +
                              " lights=" + total.Lights);
            var terrains = Terrain.activeTerrains;
            report.AppendLine("terrains=" + (terrains != null ? terrains.Length : 0));
            report.AppendLine("rendererBudgetLeft=" + remaining + "/" + budget +
                              (remaining <= 0
                                  ? "  EXHAUSTED - totals are a floor; raise the budget"
                                  : "  complete"));
            report.AppendLine("NOTE: colliders/lights are counted per row directly (not budget-gated), so a row " +
                              "with renderers=0 and colliders>0 means the fold was truncated, not that the " +
                              "container is empty.");

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     Depth-limited search for the family containers. Returns the transforms found plus the node
        ///     count, so the cost is visible rather than assumed.
        /// </summary>
        private static (List<Transform> Found, int Nodes) CollectFamilies(Transform scanRoot)
        {
            var found = new List<Transform>(FamilyContainers.Length);
            var wanted = new HashSet<string>(FamilyContainers);
            var queue = new Queue<(Transform Node, int Depth)>();
            queue.Enqueue((scanRoot, 0));
            var nodes = 1;

            while (queue.Count > 0 && wanted.Count > 0)
            {
                if (nodes >= SearchNodeBudget)
                    break;

                var (current, depth) = queue.Dequeue();
                if (depth >= SearchDepth)
                    continue;

                for (var i = 0; i < current.childCount; i++)
                {
                    var child = current.GetChild(i);
                    nodes++;
                    if (wanted.Remove(child.name))
                        found.Add(child);

                    queue.Enqueue((child, depth + 1));
                    if (nodes >= SearchNodeBudget)
                        break;
                }
            }

            return (found, nodes);
        }

        private static void Fold(Transform root, CensusTally tally, ref int remaining)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            tally.Fold(renderers, Mathf.Max(0, remaining));
            remaining = Mathf.Max(0, remaining - (renderers != null ? renderers.Length : 0));

            tally.Colliders = root.GetComponentsInChildren<Collider>(true).Length;
            tally.LodGroups = root.GetComponentsInChildren<LODGroup>(true).Length;
            tally.Lights = root.GetComponentsInChildren<Light>(true).Length;
        }

        private static string Describe(string name, CensusTally tally) =>
            name + " | " + tally.Renderers + (tally.RenderersTruncated ? "(trunc)" : string.Empty) +
            " | " + tally.Meshes.Count +
            " | " + tally.Materials.Count +
            " | " + tally.Colliders +
            " | " + tally.LodGroups +
            " | " + tally.Lights;
    }
}
#endif
