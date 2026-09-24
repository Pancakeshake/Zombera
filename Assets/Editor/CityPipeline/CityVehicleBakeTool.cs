#if UNITY_EDITOR
// CityVehicleBakeTool.cs
// Bakes the parked-vehicle prefabs into STATIC, LOD'd, plain-mesh prefabs, and nothing else.
//
// WHY THIS EXISTS. Measured on the built Large/seed-1 world (artifacts/probes/render-budget.txt):
//   1,648 parked cars = 44,914 renderers = 20% of every renderer in the scene, and of those
//   38,410 are SkinnedMeshRenderer - i.e. 100% of the world's skinned renderers are parked cars,
//   coming from ONE prefab: the ConstructionTruck at 835 instances x 46 skinned renderers.
//   A SkinnedMeshRenderer CANNOT be static-batched and CANNOT be GPU-instanced, so for that family
//   neither of the two standard draw-call levers applies at all until the meshes stop being skinned.
//
// WHAT IT DOES, per source prefab:
//   1. Instantiates the source into a TEMPORARY additive scene, so nothing in World_Gen is touched.
//   2. Unpacks it (the sources are prefab VARIANTS; a variant cannot express a component-type swap as
//      an override, which is why the bake must produce a NEW standalone prefab rather than edit one).
//   3. For every SkinnedMeshRenderer: BakeMesh into a real Mesh ASSET, then on the SAME GameObject
//      destroy the skinned renderer and add MeshFilter + MeshRenderer with that mesh and the original
//      materials. Same transform, same parent - so the rendered result is identical.
//      The baked mesh is in the renderer's LOCAL space, which is exactly why the swap is safe.
//   4. Adds an LODGroup on the root: one LOD holding every renderer, culled below a screen-relative
//      height. Near = full detail, far = not drawn at all.
//
// WHAT IT DELIBERATELY DOES NOT DO.
//   - It does not touch the vendor assets under Assets/03_ThirdParty. The sources are only READ.
//   - It does not enable GPU instancing (a separate decision, and URP's SRP Batcher may already cover
//     it - it has to be measured, not assumed).
//   - It does not flag anything BatchingStatic. Static batching would combine ~76k sub-meshes into
//     large combined meshes; that is a memory trade the owner should make knowingly, not a side effect.
//   - It does not repoint CityStreetscapeConfig. That is reported, and done separately, because
//     changing which prefab the placers use is a content decision with a visible result.

using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Bakes skinned parked-vehicle prefabs into static, LOD'd, plain-mesh prefabs.</summary>
    public static class CityVehicleBakeTool
    {
        private const string OutputDirectory = "Assets/02_Shared/Prefabs/Vehicles/Baked";
        private const string MeshDirectory = OutputDirectory + "/Meshes";
        private const string MenuRoot = "Tools/World/City/";

        /// <summary>
        ///     Below this screen-relative height a vehicle is culled entirely. A car is ~5 m long; at that
        ///     fraction of the viewport the sub-metre parts (locks, pedals, handles) are far below a pixel.
        /// </summary>
        private const float CullScreenRelativeHeight = 0.05f;

        private readonly struct BakeSpec
        {
            public readonly string SourcePath;
            public readonly string OutputName;

            public BakeSpec(string sourcePath, string outputName)
            {
                SourcePath = sourcePath;
                OutputName = outputName;
            }
        }

        /// <summary>
        ///     The two prefabs CityStreetscapeConfig.parkedCarPrefabs actually resolves to. The third entry
        ///     in that list is a dangling GUID (no .meta anywhere) and a fourth was an exact duplicate of the
        ///     second; both were removed, so these two are the whole set.
        /// </summary>
        private static readonly BakeSpec[] Specs =
        {
            new("Assets/02_Shared/Prefabs/Vehicles/ConstructionTruck_URP Variant Variant.prefab",
                "ParkedCar_Truck_Baked"),
            new("Assets/02_Shared/Prefabs/Vehicles/Wrecked_Vehicles/SM_WreckedCar Variant Variant.prefab",
                "ParkedCar_Wrecked_Baked")
        };

        /// <summary>Queues the bake and returns a status string. Nothing runs inside the MCP call.</summary>
        public static string QueueBakeVehicles()
        {
            if (EditorJobQueue.TryBegin("bake parked vehicles", RunBake, out var error))
                return "QUEUED 'bake parked vehicles' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        /// <summary>
        ///     Points <c>CityStreetscapeConfig.parkedCarPrefabs</c> at the two baked prefabs and returns a
        ///     status string. Assigns the references through the typed API rather than editing YAML, because
        ///     a hand-written {(fileID, guid)} pair is exactly the kind of edit that produces a dangling
        ///     reference - which is the defect this pass already found once in that very list.
        /// </summary>
        public static string QueuePointPlacersAtBakedVehicles()
        {
            if (EditorJobQueue.TryBegin("point placers at baked vehicles", RunPointAtBaked, out var error))
                return "QUEUED 'point placers at baked vehicles' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        private static EditorJobResult RunPointAtBaked()
        {
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                return EditorJobResult.Failure(
                    "no CityPrefabRoadNetworkBuilder in the open scene(s) - cannot resolve the live config.");
            }

            // Read the config off the builder instead of Resources.Load: the resolver's
            // Resources.Load<CityStreetscapeConfig>("World/CityStreetscapeConfig") resolves nothing, because
            // the one asset in the project is not under a Resources folder. The builder's serialized field
            // is the reference that actually feeds the placers.
            var config = builder.StreetscapeConfig;
            if (config == null)
            {
                return EditorJobResult.Failure(
                    "builder.streetscapeConfig is not assigned - the placers have no prefab source.");
            }

            var report = new StringBuilder();
            report.AppendLine("config=" + AssetDatabase.GetAssetPath(config));
            report.AppendLine("before: " + DescribeArray(config.parkedCarPrefabs));

            var truck = AssetDatabase.LoadAssetAtPath<GameObject>(OutputDirectory + "/" + Specs[0].OutputName + ".prefab");
            var car = AssetDatabase.LoadAssetAtPath<GameObject>(OutputDirectory + "/" + Specs[1].OutputName + ".prefab");
            if (truck == null || car == null)
            {
                return EditorJobResult.Failure(
                    "baked prefab missing; run the bake first. truck=" + (truck != null) + " car=" + (car != null),
                    report.ToString());
            }

            config.parkedCarPrefabs = new[] { truck, car };
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Re-read from disk, so the report describes what was SERIALIZED rather than what was assigned.
            var reread = AssetDatabase.LoadAssetAtPath<CityStreetscapeConfig>(
                AssetDatabase.GetAssetPath(config));
            report.AppendLine("after: " + DescribeArray(reread != null ? reread.parkedCarPrefabs : null));
            report.AppendLine("parkedCarLotChance=" + (reread != null ? reread.parkedCarLotChance : -1f));
            report.AppendLine("spawnParkedCars=" + (reread != null && reread.spawnParkedCars));

            var ok = reread != null && reread.parkedCarPrefabs != null && reread.parkedCarPrefabs.Length == 2;
            if (ok)
                for (var i = 0; i < reread.parkedCarPrefabs.Length; i++)
                    ok &= reread.parkedCarPrefabs[i] != null;

            return ok
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure("config did not persist the two baked prefabs", report.ToString());
        }

        private static string DescribeArray(GameObject[] prefabs)
        {
            if (prefabs == null)
                return "(null)";

            var builder = new StringBuilder("count=" + prefabs.Length);
            for (var i = 0; i < prefabs.Length; i++)
                builder.Append(" [").Append(i).Append("]=")
                    .Append(prefabs[i] != null ? prefabs[i].name : "NULL");

            return builder.ToString();
        }

        /// <summary>
        ///     Compares each baked prefab against its source WITHOUT instantiating into the world: combined
        ///     renderer bounds and triangle counts, side by side. This is the check that catches a bad bake -
        ///     a collapsed, empty or mis-scaled mesh still reports the right renderer COUNT, so counts cannot
        ///     tell a good bake from a broken one, but bounds and triangles can.
        /// </summary>
        public static string QueueVerifyBakedVehicles()
        {
            if (EditorJobQueue.TryBegin("verify baked vehicles", RunVerifyBaked, out var error))
                return "QUEUED 'verify baked vehicles' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        private static EditorJobResult RunVerifyBaked()
        {
            var report = new StringBuilder();
            var ok = true;
            for (var i = 0; i < Specs.Length; i++)
            {
                var spec = Specs[i];
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(spec.SourcePath);
                var baked = AssetDatabase.LoadAssetAtPath<GameObject>(
                    OutputDirectory + "/" + spec.OutputName + ".prefab");
                report.AppendLine();
                report.AppendLine("=== " + spec.OutputName + " ===");
                if (baked == null)
                {
                    report.AppendLine("FAILED: baked prefab missing");
                    ok = false;
                    continue;
                }

                var sourceInfo = DescribeGeometry(source);
                var bakedInfo = DescribeGeometry(baked);
                report.AppendLine("source: " + sourceInfo);
                report.AppendLine("baked : " + bakedInfo);

                var sourceBounds = CombinedBounds(source);
                var bakedBounds = CombinedBounds(baked);
                report.AppendLine("sourceBounds: " + Describe(sourceBounds));
                report.AppendLine("bakedBounds : " + Describe(bakedBounds));

                // A bake that lost the pose collapses the bounds; a bake that double-applied a root scale
                // inflates them. Either way the size ratio is what exposes it.
                var ratio = sourceBounds.size.magnitude > 0.0001f
                    ? bakedBounds.size.magnitude / sourceBounds.size.magnitude
                    : 0f;
                report.AppendLine("sizeRatio=" + ratio.ToString("F3") +
                                  (ratio > 0.9f && ratio < 1.1f ? "  OK" : "  SUSPECT (expected ~1.0)"));
                if (!(ratio > 0.9f && ratio < 1.1f))
                    ok = false;
            }

            report.AppendLine();
            report.AppendLine(ok ? "verdict: bake geometry matches the sources" : "verdict: MISMATCH - inspect above");
            return ok
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure("baked geometry does not match the sources", report.ToString());
        }

        private static string DescribeGeometry(GameObject prefab)
        {
            if (prefab == null)
                return "(missing)";

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            var skinned = 0;
            var mesh = 0;
            var triangles = 0L;
            for (var i = 0; i < renderers.Length; i++)
            {
                Mesh source = null;
                if (renderers[i] is SkinnedMeshRenderer s)
                {
                    skinned++;
                    source = s.sharedMesh;
                }
                else if (renderers[i] is MeshRenderer && renderers[i].TryGetComponent(out MeshFilter f))
                {
                    mesh++;
                    source = f.sharedMesh;
                }

                if (source != null)
                    triangles += source.triangles.Length / 3;
            }

            return "renderers=" + renderers.Length + " mesh=" + mesh + " skinned=" + skinned +
                   " triangles=" + triangles +
                   " lodGroup=" + (prefab.GetComponent<LODGroup>() != null);
        }

        private static Bounds CombinedBounds(GameObject prefab)
        {
            var renderers = prefab != null ? prefab.GetComponentsInChildren<Renderer>(true) : null;
            if (renderers == null || renderers.Length == 0)
                return default;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            return bounds;
        }

        private static string Describe(Bounds bounds) =>
            "center=" + bounds.center.ToString("F2") + " size=" + bounds.size.ToString("F2");

        private static EditorJobResult RunBake()
        {
            var report = new StringBuilder();
            report.AppendLine("outputDir=" + OutputDirectory);
            report.AppendLine("cullScreenRelativeHeight=" + CullScreenRelativeHeight);
            var failed = 0;

            EnsureFolder(OutputDirectory);
            EnsureFolder(MeshDirectory);

            // A dedicated additive scene: the sources are instantiated, unpacked and mutated, and none of
            // that may touch the built world in World_Gen.
            var scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                for (var i = 0; i < Specs.Length; i++)
                {
                    if (!BakeOne(Specs[i], scratch, report))
                        failed++;
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(scratch, removeScene: true);
            }

            report.AppendLine();
            report.AppendLine("baked=" + (Specs.Length - failed) + "/" + Specs.Length);
            return failed == 0
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure(failed + " vehicle(s) failed to bake", report.ToString());
        }

        private static bool BakeOne(BakeSpec spec, Scene scratch, StringBuilder report)
        {
            report.AppendLine();
            report.AppendLine("=== " + spec.OutputName + " ===");
            report.AppendLine("source=" + spec.SourcePath);

            var source = AssetDatabase.LoadAssetAtPath<GameObject>(spec.SourcePath);
            if (source == null)
            {
                report.AppendLine("FAILED: source prefab not found");
                return false;
            }

            var root = PrefabUtility.InstantiatePrefab(source, scratch) as GameObject;
            if (root == null)
            {
                report.AppendLine("FAILED: could not instantiate source");
                return false;
            }

            // The sources are variants nested several levels deep; a component-TYPE swap is not expressible
            // as a variant override, so the instance is fully unpacked before it is edited and re-saved.
            PrefabUtility.UnpackPrefabInstance(
                root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            root.name = spec.OutputName;

            var skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var baked = 0;
            for (var i = 0; i < skinned.Length; i++)
            {
                if (BakeSkinnedRenderer(skinned[i], spec.OutputName, i, report))
                    baked++;
            }

            var lod = AddCullLod(root);
            var outputPath = OutputDirectory + "/" + spec.OutputName + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(root, outputPath);
            UnityEngine.Object.DestroyImmediate(root);

            var renderers = AssetDatabase.LoadAssetAtPath<GameObject>(outputPath)
                .GetComponentsInChildren<Renderer>(true);
            var stillSkinned = 0;
            var meshRenderers = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] is SkinnedMeshRenderer)
                    stillSkinned++;
                else if (renderers[i] is MeshRenderer)
                    meshRenderers++;
            }

            report.AppendLine("skinnedFound=" + skinned.Length + " baked=" + baked);
            report.AppendLine("saved=" + outputPath);
            report.AppendLine("VERIFY: renderers=" + renderers.Length +
                              " meshRenderers=" + meshRenderers +
                              " skinnedRemaining=" + stillSkinned);
            report.AppendLine("VERIFY: LODGroup=" + (lod ? "present" : "MISSING"));
            return stillSkinned == 0 && lod && meshRenderers > 0;
        }

        /// <summary>
        ///     Bakes one skinned renderer into a real mesh asset and swaps it for MeshFilter + MeshRenderer on
        ///     the same GameObject. The mesh is persisted BEFORE the prefab is saved, so the prefab never
        ///     references a non-asset object (which would silently serialize as null).
        /// </summary>
        private static bool BakeSkinnedRenderer(
            SkinnedMeshRenderer skinned, string prefabName, int index, StringBuilder report)
        {
            if (skinned == null || skinned.sharedMesh == null)
                return false;

            var mesh = new Mesh();
            skinned.BakeMesh(mesh);
            mesh.RecalculateBounds();
            var meshPath = MeshDirectory + "/" + prefabName + "_" + Sanitise(skinned.name) + "_" +
                           index.ToString("D2") + ".asset";
            mesh.name = Path.GetFileNameWithoutExtension(meshPath);
            AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(meshPath));

            var host = skinned.gameObject;
            var materials = skinned.sharedMaterials;
            var shadows = skinned.shadowCastingMode;
            var receiveShadows = skinned.receiveShadows;
            var lightProbes = skinned.lightProbeUsage;
            var reflectionProbes = skinned.reflectionProbeUsage;
            var probeAnchor = skinned.probeAnchor;

            UnityEngine.Object.DestroyImmediate(skinned);

            // Some imported models carry a leftover MeshFilter next to the skinned renderer; adding a
            // second one would throw, so reuse it when it is already there.
            var filter = host.GetComponent<MeshFilter>();
            if (filter == null)
                filter = host.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = host.GetComponent<MeshRenderer>();
            if (renderer == null)
                renderer = host.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = shadows;
            renderer.receiveShadows = receiveShadows;
            renderer.lightProbeUsage = lightProbes;
            renderer.reflectionProbeUsage = reflectionProbes;
            renderer.probeAnchor = probeAnchor;
            return true;
        }

        /// <summary>
        ///     One LOD holding every renderer, so the whole vehicle culls at distance instead of drawing all
        ///     46 of its parts at any range. A single-LOD group culls below its transition height.
        /// </summary>
        private static bool AddCullLod(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                return false;

            var group = root.GetComponent<LODGroup>();
            if (group == null)
                group = root.AddComponent<LODGroup>();

            group.SetLODs(new[] { new LOD(CullScreenRelativeHeight, renderers) });
            group.animateCrossFading = false;
            group.fadeMode = LODFadeMode.None;
            group.RecalculateBounds();
            return true;
        }

        private static string Sanitise(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "mesh";

            var builder = new StringBuilder(name.Length);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                builder.Append(System.Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            }

            return builder.ToString();
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;

            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var leaf = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
                AssetDatabase.CreateFolder(parent, leaf);
        }

        // ---------------------------------------------------------------- menu

        [MenuItem(MenuRoot + "Bake Parked Vehicle Prefabs (skinned -> mesh + LOD)", priority = -490)]
        private static void MenuBake()
        {
            if (EditorJobQueue.TryBegin("bake parked vehicles", RunBake, out var error))
                return;

            Debug.LogError("[CityVehicleBakeTool] " + error);
        }
    }
}
#endif
