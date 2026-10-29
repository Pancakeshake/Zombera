#if UNITY_EDITOR
// VehicleLodPrefabTool.cs
// Imports the five LOD-chained vehicles as URP materials + LODGroup prefabs, ready for the parked-car placers.
//
// WHY THIS EXISTS. The world's parked cars come from TWO baked prefabs, and one of them - the
// ConstructionTruck - is used 835 times at 46 renderers each. Measured (artifacts/probes/render-budget.txt):
// 1,648 parked cars = 44,914 renderers = 20% of every renderer in the scene, and 100% of the world's
// SkinnedMeshRenderers, with NO LODGroup anywhere in that family. See CityVehicleBakeTool for the bake that
// made them static at all.
//
// These five vehicles are different in kind: already static, already 3 real decimated tiers, and 3-5
// renderers each instead of 46. So the win is not only variety - it is that a parked car can finally swap
// mesh detail with distance instead of holding full detail to the horizon.
//
// WHAT IT DOES, per vehicle:
//   1. Imports the three LOD FBXs with material import OFF, because the materials are built here.
//   2. Builds one URP/Lit material following the project's own recipe - _BaseMap + _BumpMap + _NORMALMAP,
//      _MetallicGlossMap NULL and a scalar _Smoothness. See ApplyMaterialRecipe for why.
//   3. Flips the normal PNG's importer to TextureImporterType.NormalMap; without it the normal map is read
//      as sRGB colour and every surface is lit as if it were painted with the map.
//   4. Builds a prefab whose root carries a LODGroup with three levels, thresholds solved per object with
//      CitySmallPropCullTool.ResolveCullThreshold rather than copied from a literal.
//
// WHAT IT DELIBERATELY DOES NOT DO.
//   - It does not repoint CityStreetscapeConfig. That is a content decision with a visible result, and it is
//     done separately - the same split CityVehicleBakeTool makes between baking and pointing.
//   - It does not add colliders. Every baked vehicle prefab in this project ships without one.
//   - It does not flag anything BatchingStatic. That is a memory trade to be made knowingly.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>Builds URP materials and LODGroup prefabs for the LOD-chained vehicles.</summary>
    public static partial class VehicleLodPrefabTool
    {
        private const string SourceRoot = "Assets/02_Shared/Meshes/Vehicles";
        private const string MaterialRoot = "Assets/02_Shared/Materials/Vehicles";
        private const string PrefabRoot = "Assets/02_Shared/Prefabs/Vehicles/Generated";
        private const string ReportPath = "artifacts/city/vehicle-lod-prefabs.txt";

        /// <summary>
        ///     Screen height is solved against these distances. A parked car is read from the pavement, so
        ///     the near tier is generous and the far tier is where a car stops being legible.
        /// </summary>
        /// <remarks>
        ///     THE FAR TIER IS THE CULL DISTANCE - the last LOD level's threshold is what Unity culls below,
        ///     so this number is the distance at which a parked car stops being drawn at all.
        ///     <para>
        ///         It was 250 m, and that is why 3,021 parked cars stayed in the visible set a long way out.
        ///         Because the threshold is solved per object, every vehicle landed on the same 250 m, which
        ///         measures 0.0325 / lodBias 2 = ~18 px of screen height. 130 m doubles that to ~34 px -
        ///         still inside the range this project already accepts (a lamp culls at 250 m on a 9.57 m
        ///         body, ~36 px) - while cutting the drawn radius roughly in half. Visible count scales with
        ///         distance squared, so (130/250)^2 keeps about 27% of them on screen.
        ///     </para>
        ///     <para>
        ///         The near two tiers are deliberately unchanged: 40 m and 100 m are where the player reads
        ///         the vehicle, and pulling those in would trade visual quality for nothing this fixes.
        ///     </para>
        /// </remarks>
        private static readonly float[] TierDistancesMeters = { 40f, 100f, CullDistanceMeters };

        /// <summary>Distance at which a parked vehicle stops being drawn. Must match the last tier.</summary>
        private const float CullDistanceMeters = 130f;

        private static readonly string[] Vehicles =
        {
            "Sedan", "Black_Jeep", "White_Jeep", "White_Ute", "Harley"
        };

        /// <summary>Queues the build and returns a status string. Nothing runs inside the tool call.</summary>
        public static string QueueBuildVehicleLodPrefabs()
        {
            if (EditorJobQueue.TryBegin("build vehicle LOD prefabs", RunBuild, out var error))
                return "QUEUED 'build vehicle LOD prefabs' -> " + EditorJobQueue.StatusPath + " (job started; results in " + ReportPath + ")";

            return "REFUSED: " + error;
        }

        private static EditorJobResult RunBuild()
        {
            var report = new StringBuilder();
            report.AppendLine("vehicle LOD prefab build");
            report.AppendLine("source  : " + SourceRoot);
            report.AppendLine("materials: " + MaterialRoot);
            report.AppendLine("prefabs : " + PrefabRoot);
            report.AppendLine();

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts/city");
            EnsureFolder(PrefabRoot);
            EnsureFolder(MaterialRoot);

            var built = new List<string>();
            var failed = new List<string>();

            foreach (var name in Vehicles)
            {
                var line = BuildOne(name, report);
                if (line != null) { built.Add(line); } else { failed.Add(name); }
            }

            report.AppendLine();
            report.AppendLine("built=" + built.Count + " failed=" + failed.Count);
            foreach (var b in built) { report.AppendLine("  OK   " + b); }
            foreach (var f in failed) { report.AppendLine("  FAIL " + f); }

            File.WriteAllText(ReportPath, report.ToString());

            if (failed.Count > 0)
                return EditorJobResult.Failure("failed: " + string.Join(", ", failed), report.ToString());
            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>One vehicle: material, normal importer, prefab. Returns null on failure.</summary>
        private static string BuildOne(string name, StringBuilder report)
        {
            var fbxPaths = new string[3];
            for (var i = 0; i < 3; i++)
            {
                fbxPaths[i] = SourceRoot + "/" + name + "/" + name + "_LOD" + i + ".fbx";
                if (!File.Exists(fbxPaths[i]))
                {
                    report.AppendLine("MISSING " + fbxPaths[i]);
                    return null;
                }
            }

            var normalPath = SourceRoot + "/" + name + "/Textures/" + name + "_Normal.png";
            var basePath = SourceRoot + "/" + name + "/Textures/" + name + "_BaseColor.png";

            ConfigureModelImporter(fbxPaths);
            ConfigureNormalImporter(normalPath);
            var material = BuildMaterial(name, basePath, normalPath, report);
            if (material == null) { return null; }

            return BuildPrefab(name, fbxPaths, material, report);
        }

        /// <summary>
        ///     Material import OFF and no colliders, matching the project's programmatic convention
        ///     (ArchKitImporter). `importMaterials` must NOT also be set - it is deprecated in this Unity
        ///     version and fails to compile, which its own comment records.
        /// </summary>
        private static void ConfigureModelImporter(string[] paths)
        {
            foreach (var path in paths)
            {
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) { continue; }

                importer.globalScale = 1f;
                importer.useFileScale = true;
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.animationType = ModelImporterAnimationType.None;
                // No `addColliders` here: the property does not exist on ModelImporter in this Unity version
                // (CS1061), even though `addColliders` is the field name in the .meta. Nothing needs it -
                // collider generation is off by default and baked vehicle prefabs ship with no collider.
                importer.SaveAndReimport();
            }
        }

        /// <summary>
        ///     A normal map must be imported AS a normal map. Read as sRGB colour it is decoded, range-shifted
        ///     and re-encoded, and the lighting comes out subtly wrong on every surface - the kind of error
        ///     that reads as "the shading is a bit off" rather than as a bug.
        /// </summary>
        private static void ConfigureNormalImporter(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) { return; }
            if (importer.textureType == TextureImporterType.NormalMap) { return; }

            importer.textureType = TextureImporterType.NormalMap;
            importer.SaveAndReimport();
        }

        /// <summary>
        ///     The project's house URP recipe, from CGDowntownBulkFixRunner.ApplyKnownGoodRecipe and
        ///     MeshyImportPipelineRunner.MaterialPolicy: basecolour and normal only, `_MetallicGlossMap` NULL,
        ///     `_Metallic = 0`, and a SCALAR smoothness.
        ///
        ///     The metallic map is deliberately not wired. All 131 first-party materials under
        ///     02_Shared/Materials carry `_MetallicGlossMap: {fileID: 0}`, and the recipe's own comment gives
        ///     the reason - a vendor roughness map is not a Unity smoothness map, and reading one as if it
        ///     were makes every surface uniformly glossy. That reasoning does NOT apply to a map packed here
        ///     (R=metallic, A=1-roughness, which is exactly what URP expects), so this is a convention
        ///     choice rather than a technical limit: pack one with scripts/blender/pack-orm-for-unity.py and
        ///     wire it if the extra fidelity is wanted.
        /// </summary>
        private static Material BuildMaterial(string name, string basePath, string normalPath, StringBuilder report)
        {
            var path = MaterialRoot + "/" + name + "_Vehicle.mat";
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                report.AppendLine("NO SHADER for " + name);
                return null;
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = shader;
            }

            SetTexture(material, "_BaseMap", basePath);
            SetTexture(material, "_MainTex", basePath);
            SetTexture(material, "_BumpMap", normalPath);
            material.EnableKeyword("_NORMALMAP");

            if (material.HasProperty("_MetallicGlossMap")) { material.SetTexture("_MetallicGlossMap", null); }
            material.DisableKeyword("_METALLICSPECGLOSSMAP");
            if (material.HasProperty("_Metallic")) { material.SetFloat("_Metallic", 0f); }
            if (material.HasProperty("_Smoothness")) { material.SetFloat("_Smoothness", 0.12f); }
            if (material.HasProperty("_Glossiness")) { material.SetFloat("_Glossiness", 0.12f); }
            if (material.HasProperty("_BumpScale")) { material.SetFloat("_BumpScale", 1f); }

            EditorUtility.SetDirty(material);
            return material;
        }

        private static void SetTexture(Material material, string property, string path)
        {
            if (!material.HasProperty(property)) { return; }
            var texture = AssetDatabase.LoadAssetAtPath<Texture>(path);
            if (texture != null) { material.SetTexture(property, texture); }
        }

        /// <summary>
        ///     Builds the prefab in a scratch additive scene so nothing in World_Gen is touched, then saves it
        ///     standalone. The three FBXs become three child objects, and the LODGroup on the root references
        ///     each level's renderers - which is what makes this a real LOD chain rather than a cull.
        /// </summary>
        private static string BuildPrefab(string name, string[] fbxPaths, Material material, StringBuilder report)
        {
            var prefabPath = PrefabRoot + "/" + name + ".prefab";
            var scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject root = null;
            try
            {
                root = new GameObject(name);
                var levels = new Renderer[3][];
                var sizeMeters = 0f;

                for (var i = 0; i < 3; i++)
                {
                    var source = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPaths[i]);
                    if (source == null)
                    {
                        report.AppendLine("FAILED to load " + fbxPaths[i]);
                        return null;
                    }

                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, scratch);
                    PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely,
                        InteractionMode.AutomatedAction);
                    instance.name = "LOD" + i;
                    instance.transform.SetParent(root.transform, false);

                    levels[i] = ApplyMaterialAndCollect(instance, material);
                    if (i == 0) { sizeMeters = MeasureSize(levels[0]); }
                }

                // Consumers place a vehicle by writing position.y from the terrain and yawing on +Z, so the
                // prefab itself must already stand at tyre contact with its nose on +Z. No guessed transform:
                // a failed normalise fails the build (see VehicleLodPrefabTool.Normalize.cs).
                if (!NormalizeVehicleFrame(root, levels[0], report)) { return null; }

                var group = root.AddComponent<LODGroup>();
                group.SetLODs(BuildLods(levels, sizeMeters));
                group.fadeMode = LODFadeMode.None;
                group.animateCrossFading = false;
                group.RecalculateBounds();

                var saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                var good = saved != null && File.Exists(prefabPath);
                report.AppendLine(string.Format(
                    "BUILT {0,-11} levels={1}/{2}/{3} renderers size={4:F2}m saved={5}",
                    name, levels[0].Length, levels[1].Length, levels[2].Length, sizeMeters, good));
                return good ? name + " -> " + prefabPath : null;
            }
            finally
            {
                if (root != null) { Object.DestroyImmediate(root); }
                EditorSceneManager.CloseScene(scratch, true);
            }
        }

        /// <summary>Assigns the material to every renderer and returns them.</summary>
        private static Renderer[] ApplyMaterialAndCollect(GameObject instance, Material material)
        {
            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (r is SkinnedMeshRenderer s) { s.sharedMaterial = material; }
                else if (r is MeshRenderer) { r.sharedMaterial = material; }
            }
            return renderers;
        }

        private static float MeasureSize(Renderer[] renderers)
        {
            if (renderers == null || renderers.Length == 0) { return 1f; }
            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++) { bounds.Encapsulate(renderers[i].bounds); }
            return Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        }

        /// <summary>
        ///     Three levels whose screen-relative heights are SOLVED per object, not copied. The project's
        ///     own solver converts "how far away should this tier still be used" into a screen height, and
        ///     solving rather than hardcoding is the documented rule - a threshold is only meaningful against
        ///     the object's size, so the same number on a Harley and a Ute means two different distances.
        ///     Heights must DESCEND, which they do because the solver is inversely proportional to distance.
        /// </summary>
        private static LOD[] BuildLods(Renderer[][] levels, float sizeMeters)
        {
            var lods = new LOD[3];
            for (var i = 0; i < 3; i++)
            {
                var height = CitySmallPropCullTool.ResolveCullThreshold(sizeMeters, TierDistancesMeters[i]);
                lods[i] = new LOD(height, levels[i]);
            }
            return lods;
        }

        /// <summary>
        ///     BOTH on-disk copies of CityStreetscapeConfig are written, and that is not belt-and-braces.
        ///
        ///     There are two assets: the authored source under 02_Shared/ScriptableObjects, and the copy
        ///     under Assets/Resources/World that Build/RuntimeResourcesBake produces from it. Which one the
        ///     placers actually read depends on execution order, because `CityPlacerPrefabResolver.Catalog`
        ///     latches FIRST-WRITER-WINS (CityPrefabRoadNetworkBuilder.Streetscape.cs: `if (streetscapeConfig
        ///     != null && CityPlacerPrefabResolver.Catalog == null)`). The placer then reads
        ///     `CityPlacerPrefabResolver.ParkedCars` and ignores its own `streetscape` argument entirely, so a
        ///     Resources.Load from any earlier placer permanently shadows the builder's field.
        ///
        ///     Measured: writing only the authored copy changed NOTHING. The world rebuilt with 7,182 parked
        ///     cars and three-tier=0 - not one of the five new vehicles was placed, and there was no error
        ///     anywhere to say so. Writing both removes the ordering question instead of predicting it.
        /// </summary>
        private static readonly string[] ConfigPaths =
        {
            "Assets/02_Shared/ScriptableObjects/World/City/CItygen/CityStreetscapeConfig.asset",
            "Assets/Resources/World/CityStreetscapeConfig.asset"
        };

        /// <summary>Queues the repoint and returns a status string.</summary>
        public static string QueuePointPlacersAtVehiclePrefabs()
        {
            if (EditorJobQueue.TryBegin("point placers at vehicle prefabs", RunPointPlacers, out var error))
                return "QUEUED 'point placers at vehicle prefabs' -> " + EditorJobQueue.StatusPath + " (results in " + ReportPath + ")";

            return "REFUSED: " + error;
        }

        /// <summary>
        ///     APPENDS the five vehicles to <c>parkedCarPrefabs</c> rather than replacing it, then re-reads
        ///     the asset from disk and asserts every entry resolves to a real prefab.
        ///
        ///     Appending is deliberate: the two entries already there are live content, and the placer picks
        ///     uniformly at random from the array, so going from 2 to 7 entries both adds variety and cuts
        ///     the ConstructionTruck's share of parked cars from ~half to ~1/7. Removing it is a content
        ///     decision with a visible result, so it is reported, not done.
        ///
        ///     The assignment goes through the typed API instead of editing YAML. A hand-written
        ///     {fileID, guid} pair is exactly how that list acquired a dangling GUID once already.
        /// </summary>
        private static EditorJobResult RunPointPlacers()
        {
            var report = new StringBuilder();
            report.AppendLine("point parked-car placers at the generated vehicles");
            var failures = new List<string>();

            foreach (var path in ConfigPaths)
            {
                if (AssetDatabase.LoadAssetAtPath<Zombera.World.Roads.CityStreetscapeConfig>(path) == null)
                {
                    report.AppendLine();
                    report.AppendLine("SKIP (absent): " + path);
                    continue;
                }
                if (!PointOne(path, report)) { failures.Add(path); }
            }

            File.WriteAllText(ReportPath, report.ToString());
            return failures.Count == 0
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure("verification failed - see " + ReportPath, report.ToString());
        }

        /// <summary>
        ///     REPLACES one config's <c>parkedCarPrefabs</c> with exactly the five generated vehicles, then
        ///     re-reads from disk and asserts every entry resolves.
        ///
        ///     This started as an append, on the reasoning that the two baked entries were live content and
        ///     the placer picks uniformly at random. The owner's call is to drop them, so the list becomes
        ///     the five - and the entries removed are NAMED in the report rather than silently discarded,
        ///     because "which content stopped appearing" is otherwise invisible once the array is rewritten.
        ///
        ///     The assets themselves are NOT deleted. ParkedCar_Truck_Baked and ParkedCar_Wrecked_Baked stay
        ///     on disk and remain referenced from other content; this only stops the parked-car placers from
        ///     using them.
        ///
        ///     The assignment goes through the typed API instead of editing YAML. A hand-written
        ///     {fileID, guid} pair is exactly how that list acquired a dangling GUID once already.
        /// </summary>
        private static bool PointOne(string path, StringBuilder report)
        {
            var config = AssetDatabase.LoadAssetAtPath<Zombera.World.Roads.CityStreetscapeConfig>(path);
            report.AppendLine();
            report.AppendLine("config: " + path);
            report.AppendLine("  before: " + Describe(config.parkedCarPrefabs));

            var kept = new List<GameObject>();
            foreach (var name in Vehicles)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabRoot + "/" + name + ".prefab");
                if (prefab == null) { report.AppendLine("  MISSING " + name); continue; }
                kept.Add(prefab);
            }

            var dropped = new List<string>();
            if (config.parkedCarPrefabs != null)
            {
                foreach (var existing in config.parkedCarPrefabs)
                {
                    if (existing == null || kept.Contains(existing)) { continue; }
                    dropped.Add(existing.name);
                }
            }

            config.parkedCarPrefabs = kept.ToArray();
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();

            var reread = AssetDatabase.LoadAssetAtPath<Zombera.World.Roads.CityStreetscapeConfig>(path);
            report.AppendLine("  after : " + Describe(reread != null ? reread.parkedCarPrefabs : null));
            report.AppendLine("  dropped: " + (dropped.Count == 0 ? "(none)" : string.Join(", ", dropped)));

            if (kept.Count != Vehicles.Length)
            {
                report.AppendLine("  VERIFY FAILED: only " + kept.Count + " of " + Vehicles.Length + " prefabs resolved");
                return false;
            }
            return VerifyEntries(reread, report);
        }

        /// <summary>Every entry must resolve after a round trip, or the list has a dangling reference again.</summary>
        private static bool VerifyEntries(Zombera.World.Roads.CityStreetscapeConfig config, StringBuilder report)
        {
            if (config == null || config.parkedCarPrefabs == null || config.parkedCarPrefabs.Length == 0)
            {
                report.AppendLine("VERIFY FAILED: the re-read list is empty");
                return false;
            }

            var nulls = 0;
            foreach (var p in config.parkedCarPrefabs) { if (p == null) { nulls++; } }
            report.AppendLine("VERIFY count=" + config.parkedCarPrefabs.Length + " null=" + nulls);
            return nulls == 0;
        }

        private static string Describe(GameObject[] prefabs)
        {
            if (prefabs == null) { return "(null)"; }
            if (prefabs.Length == 0) { return "(empty)"; }
            var names = new string[prefabs.Length];
            for (var i = 0; i < prefabs.Length; i++)
                names[i] = prefabs[i] != null ? prefabs[i].name : "<MISSING>";
            return prefabs.Length + " [" + string.Join(", ", names) + "]";
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) { return; }
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var leaf = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
            {
                EnsureFolder(parent);
                AssetDatabase.CreateFolder(parent, leaf);
            }
        }
    }
}
#endif
