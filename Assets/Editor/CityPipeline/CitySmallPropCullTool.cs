#if UNITY_EDITOR
// CitySmallPropCullTool.cs
// Puts a CULL LOD on the small-prop prefabs, so distant props stop being drawn at all.
//
// WHY. Measured with EditorFrameProbe: editor Scene View frame cost is a near-linear function of how many
// renderers are visible - 145,572 visible => 270 ms, 40,947 visible => 78 ms, i.e. ~1.9 us per visible
// renderer, in two independent runs. So the lever is to reduce VISIBLE renderers, and the cheapest way to do
// that with no occlusion bake is a per-prefab LODGroup whose last level culls.
//
// WHY TARGET METRES AND NOT ONE THRESHOLD. A LOD threshold is a fraction of the OBJECT'S OWN BOUNDS, so one
// shared value cannot express one distance. Measured in the built world with the previous shared 0.02:
//   car  1.50 m bounds -> culled at ~130 m      lamp 9.57 m bounds -> culled at ~828 m
//   bush 2.01 m bounds -> culled at ~348 m      tree 5.75 m bounds -> culled at ~996 m
// so cars vanished on zoom-out while lamps and trees stayed: 6.4x too far, from the same number. This tool
// therefore takes a DISTANCE per family and solves for the threshold each object needs to reach it.
// Threshold and distance are related by  d = size * lodBias / (2 * tan(fov/2) * threshold).
//
// WHY THE NESTED CASE IS SPECIAL. Trees are prefab VARIANTS whose root is bare but whose base prefab already
// owns a real 3-level chain (0.25 / 0.125 / 0.01). The earlier version only looked at the ROOT, found no
// LODGroup, and wrapped the whole thing in a second one - nested LODGroups are not supported by Unity. A
// wrapper around an existing chain is now REMOVED, and the inner chain's own LAST level threshold is what
// gets moved, because the last level is the one Unity culls below.
//
// WHAT IT DOES NOT DO. It does not touch layerCullDistances: that is a game-camera, script-set API and does
// NOT affect the Scene View, so it cannot move the number being measured here. It also adds no
// BatchingStatic flag - static batching would combine tens of thousands of sub-meshes into large combined
// meshes, which is a memory trade to make knowingly, not a side effect of a cull fix. Car LODs are owned by
// CityVehicleBakeTool and are NOT rewritten here: a 1.5 m car at 0.02 already culls at the ~130 m target.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Authors a cull LODGroup onto the small-prop prefabs from the live streetscape config.</summary>
    public static class CitySmallPropCullTool
    {
        private const string MenuRoot = "Tools/World/City/";

        // ── Per-family cull distances (metres) ──────────────────────────────────────────────
        // A prop is dropped once it is this far away. Sized so nothing legible is lost: a 1 m fence post
        // subtends well under a pixel at 150 m in a 60-degree view.

        private const float FenceCullMeters = 150f;
        private const float StreetLampCullMeters = 250f;
        private const float StreetSignCullMeters = 150f;
        private const float SmallPropCullMeters = 150f;
        private const float SignalCullMeters = 200f;
        private const float UtilityPoleCullMeters = 250f;
        private const float TreeCullMeters = 300f;
        private const float BushCullMeters = 150f;

        /// <summary>
        ///     Cull distance for the terrain-TREE prototype prefabs. Much further than the city trees: these
        ///     are wilderness forest instances drawn as Terrain trees, and the whole point of them is to read
        ///     as a forest to the horizon rather than to pop out at a kilometre. The terrain-side range that
        ///     has to agree with this is set in WorldTerrainGridAllocator (2 km draw, 250 m billboards).
        /// </summary>
        public const float TerrainTreeCullMeters = 2000f;

        /// <summary>Field of view the metre targets are expressed against (Scene View and game camera default).</summary>
        private const float ReferenceFovDegrees = 60f;

        /// <summary>Queues the pass and returns a status string. Nothing runs inside the MCP call.</summary>
        public static string QueueApplySmallPropCullLods()
        {
            if (EditorJobQueue.TryBegin("apply small-prop cull LODs", Run, out var error))
                return "QUEUED 'apply small-prop cull LODs' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        /// <summary>
        ///     Converts a world-space cull distance into the screen-relative threshold this object needs.
        ///     <see cref="QualitySettings.lodBias"/> scales every LOD threshold globally and the project runs
        ///     it at 2, so it is divided back out here: the achieved distance is then the requested one
        ///     whatever the global bias is set to.
        /// </summary>
        /// <remarks>
        ///     PUBLIC because this lives in Zombera.World.City.Editor while the building proxy baker is in
        ///     Zombera.Editor, which references this assembly (never the reverse), so this is the one place
        ///     both can reach. Keeping one formula is the point: an internal modifier here does not compile
        ///     at the call site.
        /// </remarks>
        public static float ResolveCullThreshold(float boundsSizeMeters, float targetMeters)
        {
            var tanHalfFov = Mathf.Tan(ReferenceFovDegrees * 0.5f * Mathf.Deg2Rad);
            var bias = Mathf.Max(0.1f, QualitySettings.lodBias);
            var threshold = boundsSizeMeters * bias / (2f * tanHalfFov * Mathf.Max(1f, targetMeters));
            return Mathf.Clamp(threshold, 0.0005f, 0.9f);
        }

        /// <summary>
        ///     Adds one cull target per fence prefab the district style rules can place, plus the
        ///     fallback and every run-end post. Labels carry the prefab name so the report
        ///     distinguishes them - several entries all labelled "fence" would read as duplicates.
        /// </summary>
        private static void AppendFenceTargets(
            List<(string Label, GameObject Prefab, float Meters)> targets,
            CityStreetscapeConfig config)
        {
            var seen = new HashSet<GameObject>();

            if (config.fencePrefab != null && seen.Add(config.fencePrefab))
                targets.Add(("fence[fallback]:" + config.fencePrefab.name, config.fencePrefab, FenceCullMeters));

            if (config.fenceStyles == null) return;

            for (var r = 0; r < config.fenceStyles.Length; r++)
            {
                var variants = config.fenceStyles[r].variants;
                if (variants == null) continue;

                for (var v = 0; v < variants.Length; v++)
                {
                    var variant = variants[v];

                    // Reference identity, not name: the same prefab listed under several rules
                    // must be culled once, and two differently-named prefabs must not collide.
                    if (variant.prefab != null && seen.Add(variant.prefab))
                        targets.Add(("fence[style]:" + variant.prefab.name, variant.prefab, FenceCullMeters));

                    // Run-end posts are placed instances too, so they need the same distance cull.
                    if (variant.endPostPrefab != null && seen.Add(variant.endPostPrefab))
                        targets.Add(("fence[post]:" + variant.endPostPrefab.name,
                                     variant.endPostPrefab, FenceCullMeters));
                }
            }
        }

        private static EditorJobResult Run()
        {
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            var config = builder != null ? builder.StreetscapeConfig : null;
            if (config == null)
            {
                // Fall back to the single asset in the project so the pass still works from a scene without
                // the builder, but say so rather than silently doing nothing.
                config = AssetDatabase.LoadAssetAtPath<CityStreetscapeConfig>(
                    "Assets/02_Shared/ScriptableObjects/World/City/CItygen/CityStreetscapeConfig.asset");
            }

            if (config == null)
                return EditorJobResult.Failure("no CityStreetscapeConfig available to resolve prop prefabs");
            var report = new StringBuilder();
            report.AppendLine("cull targets (metres): fence=" + FenceCullMeters + " lamp=" + StreetLampCullMeters +
                              " sign=" + StreetSignCullMeters + " smallProp=" + SmallPropCullMeters +
                              " signal=" + SignalCullMeters + " pole=" + UtilityPoleCullMeters +
                              " tree=" + TreeCullMeters + " bush=" + BushCullMeters);
            report.AppendLine("referenceFov=" + ReferenceFovDegrees + "deg lodBias=" + QualitySettings.lodBias);
            report.AppendLine();

            var targets = new List<(string Label, GameObject Prefab, float Meters)>
            {
                ("streetLamp", config.streetLampPrefab, StreetLampCullMeters),
                ("streetSign", config.streetSignPrefab, StreetSignCullMeters),
                ("trafficSignal", config.trafficSignalPrefab, SignalCullMeters),
                ("utilityPole", config.utilityPolePrefab, UtilityPoleCullMeters),
                ("bench", config.benchPrefab, SmallPropCullMeters),
                ("mailbox", config.mailboxPrefab, SmallPropCullMeters),
                ("fireHydrant", config.fireHydrantPrefab, SmallPropCullMeters),
                ("trashCan", config.trashCanPrefab, SmallPropCullMeters)
            };

            // Fences are no longer one prefab. `fencePrefab` is only the fallback now - the lots are
            // actually fenced by the district style rules - so culling must cover the style prefabs
            // too, or every placed fence would keep its unculled default while the one prefab nobody
            // places gets a LODGroup.
            AppendFenceTargets(targets, config);

            var applied = 0;
            var skipped = 0;
            var failed = 0;
            var repointedLamp = false;
            var seen = new HashSet<string>();

            for (var i = 0; i < targets.Count; i++)
            {
                var label = targets[i].Label;
                var prefab = targets[i].Prefab;
                var meters = targets[i].Meters;
                if (prefab == null)
                {
                    report.AppendLine(label + ": (not assigned in config)");
                    continue;
                }

                var path = AssetDatabase.GetAssetPath(prefab);
                if (string.IsNullOrEmpty(path))
                {
                    report.AppendLine(label + ": no asset path (not a project asset)");
                    failed++;
                    continue;
                }

                // Several families share one prefab; apply once and say which label it served.
                if (!seen.Add(path))
                {
                    report.AppendLine(label + ": same asset as an earlier row (" + path + ") - skipped");
                    skipped++;
                    continue;
                }

                // A raw MODEL cannot take an LODGroup: LoadPrefabContents refuses anything that is not a
                // prefab. The street lamp is exactly this case - a .obj from EasyRoads used directly as the
                // placed prefab - so it is wrapped in a project-owned prefab that can carry the cull.
                if (!path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                {
                    var wrapper = WrapModelWithCullLod(path, label, meters, report);
                    if (wrapper == null)
                    {
                        failed++;
                        continue;
                    }

                    if (object.ReferenceEquals(config.streetLampPrefab, prefab))
                    {
                        config.streetLampPrefab = wrapper;
                        repointedLamp = true;
                    }

                    applied++;
                    continue;
                }

                if (ApplyCullLod(path, meters, report))
                    applied++;
                else
                    failed++;
            }

            if (repointedLamp)
            {
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssets();
                report.AppendLine("repointed streetscapeConfig.streetLampPrefab -> " +
                                  AssetDatabase.GetAssetPath(config.streetLampPrefab));
            }

            ApplyCullLodsToTreeFolder(config, report, ref applied, ref failed);
            ApplyCullLodsToTerrainTreeFolder(report, ref applied, ref failed);

            report.AppendLine();
            report.AppendLine("applied=" + applied + " skippedDuplicate=" + skipped + " failed=" + failed);
            report.AppendLine("NOTE: prop instances come from Object.Instantiate (no prefab link), so family rows " +
                              "take effect on the NEXT world build. The tree rows are prefab INSTANCES and apply live.");
            return failed == 0
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure(failed + " prefab(s) failed", report.ToString());
        }

        /// <summary>
        ///     Makes the prefab stop being drawn beyond <paramref name="targetMeters"/>.
        ///     <list type="bullet">
        ///         <item>a cull wrapper around an existing LOD chain is REMOVED (nesting is unsupported) and
        ///               the surviving chain's last level is retargeted;</item>
        ///         <item>otherwise only the LAST level's threshold is moved, since that is the one Unity
        ///               culls below - earlier levels keep the artist's authored switching distances;</item>
        ///         <item>a prefab with no LODGroup at all gets a single-level cull group.</item>
        ///     </list>
        ///     Idempotent: a second run resolves the same threshold and writes the same values.
        /// </summary>
        private static bool ApplyCullLod(string assetPath, float targetMeters, StringBuilder report,
            bool unwrapNestedWrapper = true)
        {
            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(assetPath);
                if (root == null)
                {
                    report.AppendLine(assetPath + ": could not load prefab contents");
                    return false;
                }

                var renderers = root.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                {
                    report.AppendLine(assetPath + ": no renderers - nothing to cull");
                    return false;
                }

                var rootGroup = root.GetComponent<LODGroup>();
                var nestedGroup = FindNestedLodGroup(root);
                var removedWrapper = false;
                LODGroup group;

                // A pre-existing chain ANYWHERE in the prefab always wins over the root. Nested LODGroups are
                // not supported - Unity logs "Renderer ... is registered with more than one LODGroup" and only
                // one of them can win - so a root group found alongside a nested one is a wrapper this tool
                // added on an earlier run and is removed here. Testing only the root (as this tool first did)
                // both WRAPPED the trees and, once the wrapper was gone, re-added it on the next run.
                if (nestedGroup != null && unwrapNestedWrapper)
                {
                    if (rootGroup != null)
                    {
                        Object.DestroyImmediate(rootGroup, true);
                        removedWrapper = true;
                    }

                    // The chain is retargeted below: those trees inherit it from a third-party base prefab
                    // whose last level is 0.01 (~996 m), further out than the wrapper it replaces, so removing
                    // the wrapper without moving that level would make culling WORSE.
                    group = nestedGroup;
                }
                else
                {
                    // unwrapNestedWrapper:false - the ROOT group is load bearing and must survive. That is the
                    // case for Terrain tree prototypes: Unity instances a terrain tree from the prefab's own
                    // level, and removing the root group made it report "couldn't be instanced because the
                    // prefab contains no valid mesh renderer" - i.e. the whole forest stopped drawing.
                    group = rootGroup;
                }

                if (group == null)
                {
                    group = root.AddComponent<LODGroup>();
                    group.SetLODs(new[] { new LOD(1f, renderers) });
                }

                group.animateCrossFading = false;
                group.fadeMode = LODFadeMode.None;
                group.RecalculateBounds();

                var lods = group.GetLODs();
                if (lods.Length == 0)
                {
                    group.SetLODs(new[] { new LOD(1f, renderers) });
                    lods = group.GetLODs();
                }

                var lastIndex = lods.Length - 1;
                var threshold = ResolveCullThreshold(group.size, targetMeters);

                // Levels must stay in descending threshold order, so never cross the level above.
                var clamped = false;
                if (lastIndex > 0 && threshold >= lods[lastIndex - 1].screenRelativeTransitionHeight)
                {
                    threshold = lods[lastIndex - 1].screenRelativeTransitionHeight * 0.95f;
                    clamped = true;
                }

                lods[lastIndex].screenRelativeTransitionHeight = threshold;
                group.SetLODs(lods);
                group.RecalculateBounds();

                PrefabUtility.SaveAsPrefabAsset(root, assetPath);
                report.AppendLine(assetPath + ": levels=" + lods.Length + " size=" + group.size.ToString("F2") +
                                  "m target=" + targetMeters + "m -> lastThr=" + threshold.ToString("F4") +
                                  (clamped ? " (CLAMPED below the level above)" : string.Empty) +
                                  " group=" + (removedWrapper ? "'" + group.gameObject.name + "' (wrapper removed, inherited chain retargeted)" : "root") +
                                  " renderers=" + renderers.Length);
                return true;
            }
            catch (System.Exception exception)
            {
                report.AppendLine(assetPath + ": EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                return false;
            }
            finally
            {
                if (root != null)
                    PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>First LODGroup strictly below <paramref name="root"/>, or null.</summary>
        private static LODGroup FindNestedLodGroup(GameObject root)
        {
            var groups = root.GetComponentsInChildren<LODGroup>(true);
            for (var i = 0; i < groups.Length; i++)
                if (groups[i] != null && groups[i].gameObject != root)
                    return groups[i];

            return null;
        }

        /// <summary>
        ///     Wraps a raw model asset in a project-owned prefab carrying the cull LOD, so a family that is
        ///     currently a bare .obj can be culled like the others. Returns the new prefab, or null.
        /// </summary>
        private static GameObject WrapModelWithCullLod(string modelPath, string label, float targetMeters,
            StringBuilder report)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null)
            {
                report.AppendLine(modelPath + ": could not load as a model asset");
                return null;
            }

            const string folder = "Assets/02_Shared/Prefabs/Props Library/Lamps";
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/02_Shared/Prefabs/Props", "Lamps");

            var outputPath = folder + "/SM_StreetLamp_Culled.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(outputPath);
            if (existing != null)
            {
                // Already wrapped by an earlier run - retarget its cull instead of leaving the old number.
                if (ApplyCullLod(outputPath, targetMeters, report))
                    return existing;

                report.AppendLine(label + ": wrapper exists but could not be retargeted (" + outputPath + ")");
                return existing;
            }

            GameObject instance = null;
            try
            {
                instance = Object.Instantiate(model);
                instance.name = "SM_StreetLamp_Culled";

                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                {
                    report.AppendLine(modelPath + ": model has no renderers - nothing to cull");
                    return null;
                }

                var group = instance.AddComponent<LODGroup>();
                group.SetLODs(new[] { new LOD(1f, renderers) });
                group.animateCrossFading = false;
                group.fadeMode = LODFadeMode.None;
                group.RecalculateBounds();

                var threshold = ResolveCullThreshold(group.size, targetMeters);
                group.SetLODs(new[] { new LOD(threshold, renderers) });
                group.RecalculateBounds();

                var wrapper = PrefabUtility.SaveAsPrefabAsset(instance, outputPath);
                report.AppendLine(modelPath + ": wrapped as " + outputPath + " size=" + group.size.ToString("F2") +
                                  "m target=" + targetMeters + "m -> cull thr=" + threshold.ToString("F4") +
                                  " over " + renderers.Length + " renderer(s)");
                return wrapper;
            }
            catch (System.Exception exception)
            {
                report.AppendLine(modelPath + ": EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                return null;
            }
            finally
            {
                if (instance != null)
                    Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        ///     Applies the cull LOD to the CITY TREE prefabs. They are not a single config reference: the
        ///     builder loads every root-level prefab from <c>streetscapeConfig.treePrefabFolder</c> through
        ///     CityLotDecorationCatalogLoader (name-filtered, root-level only), and places ~9,600 of them.
        ///     Bushes are separated from trees by name so the two get different distances.
        /// </summary>
        /// <remarks>
        ///     The loader is <c>internal</c> to Zombera.World.City and so is not callable from an editor
        ///     assembly, so the folder is enumerated here with the SAME root-level rule the loader uses. The
        ///     name filter is not replicated: this is a dedicated Nature folder whose root holds only the
        ///     tree/bush prefabs, and applying a cull to all of them is what the family wants anyway.
        /// </remarks>
        private static void ApplyCullLodsToTreeFolder(
            CityStreetscapeConfig config, StringBuilder report, ref int applied, ref int failed)
        {
            // A local fallback rather than CityLotDecorationCatalogLoader.DefaultTreeFolder: that constant is
            // the real owner, but it is `internal` to another assembly and widening it to save repeating one
            // path is a worse trade than keeping the copy visible here. This copy is the one that still said
            // Props/Nature after the gallery moved, which is exactly why the path is spelled out in full.
            var folder = string.IsNullOrWhiteSpace(config.treePrefabFolder)
                ? "Assets/02_Shared/Prefabs/Props Library/Nature"
                : config.treePrefabFolder.Replace('\\', '/').TrimEnd('/');

            report.AppendLine();
            report.AppendLine("-- tree folder: " + folder + " --");
            if (!AssetDatabase.IsValidFolder(folder))
            {
                report.AppendLine("not a valid folder - skipped");
                return;
            }

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            var seenTrees = 0;
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                // Root-level only, exactly as CityLotDecorationCatalogLoader does it.
                var lastSlash = path.LastIndexOf('/');
                var parent = lastSlash > 0 ? path.Substring(0, lastSlash) : string.Empty;
                if (!string.Equals(parent, folder, System.StringComparison.OrdinalIgnoreCase))
                    continue;

                seenTrees++;
                var meters = path.IndexOf("Bush", System.StringComparison.OrdinalIgnoreCase) >= 0
                    ? BushCullMeters
                    : TreeCullMeters;
                if (ApplyCullLod(path, meters, report))
                    applied++;
                else
                    failed++;
            }

            report.AppendLine("tree prefabs seen (root level)=" + seenTrees);
        }

        /// <summary>
        ///     Retargets the TERRAIN-TREE prototype prefabs. These are the prefabs Unity draws as Terrain tree
        ///     instances for the wilderness forest, and their LODGroup's last level is what decides how far a
        ///     tree is drawn at all - it was 0.01, about 1 km for a 5.75 m tree, so the forest vanished just
        ///     past the city.
        /// </summary>
        /// <remarks>
        ///     Only the LAST level is moved, so each prefab keeps its authored mesh-to-far-mesh switch at 0.3
        ///     and gets a cull distance in metres like every other prop family here.
        /// </remarks>
        private static void ApplyCullLodsToTerrainTreeFolder(StringBuilder report, ref int applied, ref int failed)
        {
            const string folder = "Assets/03_ThirdParty/_ZomberaFixes/TerrainTreeLods";

            report.AppendLine();
            report.AppendLine("-- terrain tree LOD prefabs: " + folder + " target=" + TerrainTreeCullMeters + "m --");
            if (!AssetDatabase.IsValidFolder(folder))
            {
                report.AppendLine("not a valid folder - skipped");
                return;
            }

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            var seen = 0;
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                seen++;
                // unwrapNestedWrapper:false - a Terrain tree prototype must keep its ROOT LODGroup, which is
                // what Unity instances the tree from. Removing it produced "couldn't be instanced because the
                // prefab contains no valid mesh renderer" and the forest stopped drawing entirely.
                if (ApplyCullLod(path, TerrainTreeCullMeters, report, unwrapNestedWrapper: false))
                    applied++;
                else
                    failed++;
            }

            report.AppendLine("terrain tree prefabs seen=" + seen);
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuRoot + "Apply Small-Prop Cull LODs", priority = -488)]
        private static void MenuApply()
        {
            if (EditorJobQueue.TryBegin("apply small-prop cull LODs", Run, out var error))
                return;

            Debug.LogError("[CitySmallPropCullTool] " + error);
        }
    }
}
#endif
