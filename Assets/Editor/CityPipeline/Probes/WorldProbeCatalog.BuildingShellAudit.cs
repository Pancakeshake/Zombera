#if UNITY_EDITOR
// WorldProbeCatalog.BuildingShellAudit.cs
// IS THERE A DOORWAY IN THE THING WE WOULD BAKE?
//
// WHY THIS DECIDES THE FIX. The structure audit showed 4,506 placed buildings, every one of them a PROXY clone
// (BuildingProxyBaker / StreamedCityProxySwapTool), every one carrying a single BoxCollider that covers the whole
// footprint, and no collider on the NavMesh blocker layer. Two fixes are available and they are not compatible:
//
//   Bake the BOX   -> a solid block the size of the house. Nothing walks through a wall, and nothing walks IN
//                     either, because a box has no doorway by construction.
//   Bake the SHELL -> the walls become solid and whatever opening the shell already has stays open, which is the
//                     ideal answer IF the opening exists.
//
// "The proxies are visual-only" is not enough to decide it: a visual shell can still be modelled with a door hole,
// and whether it is decides which fix is right. So this probe measures it - per proxy, the renderer names, which
// meshes are shells versus interiors, and whether the shell renderer is allowed to CAST SHADOWS, which a renderer
// with no shadow casting almost always is because MeshRenderer.shadowCastingMode was turned off, a tell that the
// part was authored as an interior or a cut-away rather than as solid geometry.
//
// It also reports the object count the bake would take on, because blockers are per-collider build sources: 4,506
// houses is an order of magnitude fewer objects than 51,510 fence panels, but each one is a 17 m building rather
// than a 4 m panel, so Recast's work per tile is the thing to watch.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string BuildingShellProbe = "building-shell-audit";

        /// <summary>Proxies examined. Each one costs a few GetComponents, so this is generous.</summary>
        private const int DefaultShellAuditBudget = 120;

        /// <summary>Mesh names printed per distinct combination, so the report stays readable.</summary>
        private const int MaxShellSamples = 8;

        /// <summary>Height above the shell's own base at which the horizontal doorway rays are cast.</summary>
        private const float DoorTestHeightMeters = 1.2f;

        private static EditorJobResult RunBuildingShellAudit(int sampleBudget)
        {
            var budget = Mathf.Max(4, sampleBudget);
            var builder = Object.FindFirstObjectByType<Zombera.World.Roads.CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                return EditorJobResult.Failure(
                    "no CityPrefabRoadNetworkBuilder in the open scene(s) - open the built World scene first.");
            }

            var areas = builder.transform.Find("CityNamedAreas");
            if (areas == null) return EditorJobResult.Failure("no CityNamedAreas container under the world builder");

            var report = new StringBuilder();
            report.AppendLine("scanRoot=" + builder.transform.name + " instanceBudget=" + budget);

            var samples = CollectProxySamples(areas, budget);
            report.AppendLine("proxiesExamined=" + samples.Count);
            if (samples.Count == 0)
            {
                return EditorJobResult.Failure(
                    "no '" + PlacedBuildingsContainerName + "' children with renderers found - is this the built scene?");
            }

            AppendRendererComposition(report, samples);
            AppendBoundsAgainstCollider(report, samples);
            AppendDoorOpeningTest(report, samples);
            AppendBakeCostShape(report, samples);

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     THE DECIDING TEST. Is there a hole in the wall we would bake?
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         Every proxy's only collider is one box the size of the whole shell, and a box has no doorway. So
        ///         the real question is whether the SHELL MESH would leave an opening if it were the bake shape
        ///         instead. Mesh readability cannot answer that (the shell comes from a baked
        ///         <c>_ProxyMeshes.asset</c> whose vertices are not available), but geometry can: cast rays
        ///         horizontally at door height straight through the building along an axis and count how many hit
        ///         wall.
        ///     </para>
        ///     <para>
        ///         A CLOSED HOUSE HITS THE SAME NUMBER OF WALLS ON EVERY RAY. A house with a doorway hits ONE
        ///         FEWER on the rays that pass through it, so the count drops from two to one (or one to zero). That
        ///         is a shape no tidy solid building can produce, which is why the ranges are reported rather than
        ///         just a flag.
        ///     </para>
        ///     <para>
        ///         Rays are cast ONLY against the shell renderer's own geometry by hiding the interiors for the
        ///         duration - an interior wall standing in a doorway would otherwise read as a blocked door.
        ///     </para>
        /// </remarks>
        private static void AppendDoorOpeningTest(StringBuilder builder, List<ProxySample> samples)
        {
            builder.AppendLine();
            builder.AppendLine("[door opening test - rays at door height straight through the shell]");

            var tested = 0;
            var withOpening = 0;
            var sealed_ = 0;
            var minHits = int.MaxValue;
            var maxHits = 0;
            var samplesPrinted = 0;

            for (var i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                if (sample.Root == null) continue;

                var shell = FindRenderer(sample.Renderers, "Shell");
                if (shell == null || shell.GetComponent<MeshFilter>() == null) continue;

                var interiors = new List<Renderer>();
                for (var r = 0; r < sample.Renderers.Length; r++)
                    if (sample.Renderers[r] != null && sample.Renderers[r] != shell) interiors.Add(sample.Renderers[r]);

                var wasEnabled = new bool[interiors.Count];
                for (var r = 0; r < interiors.Count; r++)
                {
                    wasEnabled[r] = interiors[r].enabled;
                    interiors[r].enabled = false;
                }

                try
                {
                    var bounds = shell.bounds;
                    var doorHeight = bounds.min.y + DoorTestHeightMeters;
                    var rayLength = bounds.size.x + 2f;
                    var hits = new List<int>();

                    var steps = 11;
                    for (var s = 0; s < steps; s++)
                    {
                        var t = -0.45f + 0.9f * s / (steps - 1);
                        var z = bounds.center.z + t * bounds.size.z;
                        var origin = new Vector3(bounds.min.x - 1f, doorHeight, z);
                        var count = Physics.RaycastAll(origin, Vector3.right, rayLength, ~0,
                            QueryTriggerInteraction.Ignore).Length;
                        hits.Add(count);
                        minHits = Mathf.Min(minHits, count);
                        maxHits = Mathf.Max(maxHits, count);
                    }

                    tested++;
                    var hasOpening = false;
                    for (var h = 0; h < hits.Count; h++)
                    {
                        if (hits[h] >= minHits) continue;
                        hasOpening = true;
                        break;
                    }

                    if (hasOpening) withOpening++;
                    else sealed_++;

                    if (samplesPrinted >= MaxShellSamples) continue;

                    samplesPrinted++;
                    builder.AppendLine("  " + sample.Root.name + " shellHitsX=[" + string.Join(",", hits) + "]"
                                       + " min=" + minHits + " max=" + maxHits
                                       + (hasOpening ? "  <- AN OPENING (fewer walls on some rays)" : "  <- uniform (sealed)"));
                }
                finally
                {
                    for (var r = 0; r < interiors.Count; r++)
                        interiors[r].enabled = wasEnabled[r];
                }
            }

            builder.AppendLine("  tested=" + tested + " withOpening=" + withOpening + " uniform=" + sealed_
                               + " | rayHitCount min=" + (minHits == int.MaxValue ? 0 : minHits) + " max=" + maxHits);
            if (tested == 0)
            {
                builder.AppendLine("  NOT MEASURED: no shell renderer was found, so the bake shape cannot be judged.");
            }
            else if (withOpening == 0)
            {
                builder.AppendLine("  >>> EVERY tested shell presents a UNIFORM wall at door height: the geometry has no");
                builder.AppendLine("      doorway. Baking the shell would wall the houses up exactly like baking the box.");
            }
            else
            {
                builder.AppendLine("  >>> " + withOpening + " of " + tested + " shells HAVE a gap at door height. Those");
                builder.AppendLine("      can be baked as geometry and stay enterable; the uniform ones cannot.");
            }
        }

        /// <summary>First renderer whose GameObject name contains <paramref name="fragment" />, or null.</summary>
        private static Renderer FindRenderer(Renderer[] renderers, string fragment)
        {
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null &&
                    renderers[i].gameObject.name.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return renderers[i];
                }
            }

            return null;
        }

        /// <summary>One inspected proxy: its renderers and the collider that a bake would take.</summary>
        private sealed class ProxySample
        {
            public Transform Root;
            public Renderer[] Renderers;
            public Collider[] Colliders;
            public Bounds RenderBounds;
        }

        /// <summary>
        ///     One proxy every area, so a 120-instance budget is not spent inside the first district. Same
        ///     round-robin as the other audits, for the same measured reason.
        /// </summary>
        private static List<ProxySample> CollectProxySamples(Transform areas, int budget)
        {
            var containers = new List<Transform>();
            var candidates = areas.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < candidates.Length; i++)
            {
                var node = candidates[i];
                if (node != null && string.Equals(node.name, PlacedBuildingsContainerName, System.StringComparison.Ordinal))
                    containers.Add(node);
            }

            var samples = new List<ProxySample>(budget);
            if (containers.Count == 0) return samples;

            var cursors = new int[containers.Count];
            var exhausted = 0;
            while (samples.Count < budget && exhausted < containers.Count)
            {
                exhausted = 0;
                for (var c = 0; c < containers.Count && samples.Count < budget; c++)
                {
                    var container = containers[c];
                    while (cursors[c] < container.childCount)
                    {
                        var child = container.GetChild(cursors[c]++);
                        if (child == null) continue;

                        var renderers = child.GetComponentsInChildren<Renderer>(true);
                        if (renderers.Length == 0) continue;

                        samples.Add(new ProxySample
                        {
                            Root = child,
                            Renderers = renderers,
                            Colliders = child.GetComponentsInChildren<Collider>(true),
                            RenderBounds = Combine(renderers)
                        });
                        break;
                    }

                    if (cursors[c] >= container.childCount) exhausted++;
                }
            }

            return samples;
        }

        /// <summary>
        ///     What the proxy is made of: the shell/interior split by name, the shadow mode (a renderer with
        ///     shadows OFF is usually a cut-away or an interior, not solid geometry), and the child layout.
        /// </summary>
        private static void AppendRendererComposition(StringBuilder builder, List<ProxySample> samples)
        {
            builder.AppendLine();
            builder.AppendLine("[what the proxy is made of]");

            var rendererCounts = new SortedDictionary<int, int>();
            var nameHistogram = new SortedDictionary<string, int>();
            var shadowHistogram = new SortedDictionary<string, int>();
            var distinctMeshes = new HashSet<int>();
            var samplesPrinted = 0;
            var shadowOffRenderers = 0;

            for (var i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                rendererCounts[sample.Renderers.Length] =
                    rendererCounts.TryGetValue(sample.Renderers.Length, out var seen) ? seen + 1 : 1;

                var describeThis = samplesPrinted < MaxShellSamples;
                var line = new StringBuilder();

                for (var r = 0; r < sample.Renderers.Length; r++)
                {
                    var renderer = sample.Renderers[r];
                    if (renderer == null) continue;

                    var name = renderer.gameObject.name;
                    nameHistogram[name] = nameHistogram.TryGetValue(name, out var seenName) ? seenName + 1 : 1;

                    var shadow = renderer.shadowCastingMode.ToString();
                    shadowHistogram[shadow] = shadowHistogram.TryGetValue(shadow, out var seenShadow) ? seenShadow + 1 : 1;
                    if (renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off) shadowOffRenderers++;

                    var mesh = renderer.GetComponent<MeshFilter>() != null
                        ? renderer.GetComponent<MeshFilter>().sharedMesh
                        : null;
                    if (mesh != null) distinctMeshes.Add(mesh.GetInstanceID());

                    if (describeThis)
                    {
                        line.AppendLine("    '" + name + "' mesh='" + (mesh != null ? mesh.name : "<none>") +
                                        "' verts=" + (mesh != null ? mesh.vertexCount : 0) +
                                        " subMeshes=" + (mesh != null ? mesh.subMeshCount : 0) +
                                        " shadows=" + shadow +
                                        " enabled=" + renderer.enabled +
                                        " bounds=" + renderer.bounds.size.ToString("F2"));
                    }
                }

                if (!describeThis) continue;

                samplesPrinted++;
                builder.AppendLine("  proxy " + sample.Root.name + " (" + sample.Renderers.Length + " renderer(s)):");
                builder.Append(line);
            }

            builder.AppendLine("  renderers per proxy: " + Describe(rendererCounts));
            builder.AppendLine("  renderer child names: " + Describe(nameHistogram));
            builder.AppendLine("  shadowCastingMode: " + Describe(shadowHistogram));
            builder.AppendLine("  renderers with shadows OFF=" + shadowOffRenderers + " of " + samples.Count +
                               " proxies | distinctMeshes=" + distinctMeshes.Count);
            builder.AppendLine("  A shell mesh with a doorway is still a closed wall to Recast wherever it is solid; what");
            builder.AppendLine("  matters is whether the SHELL mesh itself has a gap at the door, which the per-proxy");
            builder.AppendLine("  listing above shows by naming the shell and interior parts separately.");
        }

        /// <summary>
        ///     How big the bake's obstacles would be: the renderer bounds against the collider that would be baked.
        ///     A collider that matches the shell bounds is the box that seals the house; a collider smaller than the
        ///     shell is a wall or a door frame the bake could take without sealing it.
        /// </summary>
        private static void AppendBoundsAgainstCollider(StringBuilder builder, List<ProxySample> samples)
        {
            builder.AppendLine();
            builder.AppendLine("[would the bake seal the house?]");

            var colliderTypes = new SortedDictionary<string, int>();
            var identical = 0;
            var smaller = 0;
            var larger = 0;
            var ratioSum = 0f;
            var ratioMin = float.MaxValue;
            var ratioMax = float.MinValue;

            for (var i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                if (sample.Colliders.Length == 0) continue;

                for (var c = 0; c < sample.Colliders.Length; c++)
                {
                    var collider = sample.Colliders[c];
                    if (collider == null) continue;

                    var typeName = collider.GetType().Name;
                    colliderTypes[typeName] = colliderTypes.TryGetValue(typeName, out var seen) ? seen + 1 : 1;

                    var cloud = collider.bounds.size;
                    var shell = sample.RenderBounds.size;
                    var cloudVolume = cloud.x * cloud.y * cloud.z;
                    var shellVolume = shell.x * shell.y * shell.z;
                    if (shellVolume <= 0.01f) continue;

                    var ratio = cloudVolume / shellVolume;
                    ratioSum += ratio;
                    ratioMin = Mathf.Min(ratioMin, ratio);
                    ratioMax = Mathf.Max(ratioMax, ratio);
                    if (ratio > 0.95f) identical++;
                    else if (ratio >= 0.6f) larger++;
                    else smaller++;
                }
            }

            builder.AppendLine("  colliderTypes: " + Describe(colliderTypes));
            builder.AppendLine("  collider volume / shell volume: mean=" + (ratioSum / Mathf.Max(1, samples.Count)).ToString("F3")
                               + " min=" + ratioMin.ToString("F3") + " max=" + ratioMax.ToString("F3"));
            builder.AppendLine("  covers the whole shell (>0.95)=" + identical
                               + " most of it (0.6-0.95)=" + larger + " less than that=" + smaller);
            if (identical > 0)
            {
                builder.AppendLine("  >>> " + identical + " collider(s) are the WHOLE SHELL as one shape. Baking those");
                builder.AppendLine("      seals the building: a box has no doorway, so there is nowhere to walk in.");
            }
        }

        /// <summary>The object count and per-tile work a building blocker pass would add.</summary>
        private static void AppendBakeCostShape(StringBuilder builder, List<ProxySample> samples)
        {
            builder.AppendLine();
            builder.AppendLine("[what it would cost the bake]");

            var withCollider = 0;
            var totalColliders = 0;
            for (var i = 0; i < samples.Count; i++)
            {
                totalColliders += samples[i].Colliders.Length;
                if (samples[i].Colliders.Length > 0) withCollider++;
            }

            builder.AppendLine("  sampled=" + samples.Count + " | withCollider=" + withCollider
                               + " collidersPerProxy=" + (totalColliders / (float)Mathf.Max(1, samples.Count)).ToString("F2"));
            builder.AppendLine("  Every collider on the blocker layer becomes one NavMesh BUILD SOURCE per tile it");
            builder.AppendLine("  intersects, so this is the count that decides whether the blocker pass stays cheap. The");
            builder.AppendLine("  fence change added 51,510 of them across the whole world; compare the tiles per probe.");
        }

        private static Bounds Combine(Renderer[] renderers)
        {
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            return bounds;
        }
    }
}
#endif
