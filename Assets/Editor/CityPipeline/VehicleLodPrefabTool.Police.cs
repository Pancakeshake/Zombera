#if UNITY_EDITOR
// VehicleLodPrefabTool.Police.cs
// Builds the Police_Interceptor through the existing five-car pipeline, then wires the packed metallic mask
// and points the directed-vehicle catalog at the result. Queued as an EditorJobQueue job - nothing runs
// inside the tool call (see VehicleLodPrefabTool.QueueBuildVehicleLodPrefabs for the same shape).
//
// WHY A SEPARATE ENTRY POINT. The shared `Vehicles` array is the PARKED/AMBIENT fleet; the police car must
// never appear as either, so it is deliberately NOT in that array. It is built with the same BuildOne so the
// pivot/nose normalisation, the LOD chain and the report format are identical, and only the destination
// catalog differs (TrafficVehicleCatalog, not CityStreetscapeConfig.parkedCarPrefabs).

using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.Editor
{
    public static partial class VehicleLodPrefabTool
    {
        private const string PoliceName = "Police_Interceptor";
        private const string PoliceSourceRoot = SourceRoot + "/" + PoliceName;
        private const string PolicePrefabPath = PrefabRoot + "/" + PoliceName + ".prefab";
        private const string PoliceMaterialPath = MaterialRoot + "/" + PoliceName + "_Vehicle.mat";
        private const string PoliceMaskPath = PoliceSourceRoot + "/Textures/" + PoliceName + "_MetallicSmoothness.png";
        private const string PoliceReportPath = "artifacts/city/police-interceptor-build.txt";

        /// <summary>Resources asset the runtime loads once; created or updated by this job.</summary>
        private const string TrafficCatalogPath = "Assets/Resources/World/TrafficVehicleCatalog.asset";

        /// <summary>
        ///     What <see cref="BuildOne" /> expects on disk. The export ships <c>_basecolor</c>/<c>_normal</c>
        ///     lowercase next to the FBXs, so the slot copies them into a <c>Textures/</c> folder under the
        ///     <see cref="BuildOne" /> names - the pipeline is not changed for one car.
        /// </summary>
        private static readonly string[] PoliceInputPaths =
        {
            PoliceSourceRoot + "/" + PoliceName + "_LOD0.fbx",
            PoliceSourceRoot + "/" + PoliceName + "_LOD1.fbx",
            PoliceSourceRoot + "/" + PoliceName + "_LOD2.fbx",
            PoliceSourceRoot + "/Textures/" + PoliceName + "_BaseColor.png",
            PoliceSourceRoot + "/Textures/" + PoliceName + "_Normal.png",
            PoliceMaskPath
        };

        /// <summary>Queues the police build and returns a status string. Nothing runs inside the tool call.</summary>
        public static string QueueBuildPoliceInterceptor()
        {
            if (EditorJobQueue.TryBegin("build police interceptor", RunBuildPoliceInterceptor, out var error))
                return "QUEUED 'build police interceptor' -> " + EditorJobQueue.StatusPath +
                       " (job started; results in " + PoliceReportPath + ")";

            return "REFUSED: " + error;
        }

        private static EditorJobResult RunBuildPoliceInterceptor()
        {
            var report = new StringBuilder();
            report.AppendLine("police interceptor build");
            report.AppendLine("source  : " + PoliceSourceRoot);
            report.AppendLine("material: " + PoliceMaterialPath);
            report.AppendLine("prefab  : " + PolicePrefabPath);
            report.AppendLine("catalog : " + TrafficCatalogPath);
            report.AppendLine();

            if (!PoliceInputsPresent(report))
                return FailPoliceBuild(report, "missing police interceptor inputs");

            EnsureFolder(PrefabRoot);
            EnsureFolder(MaterialRoot);

            var built = BuildOne(PoliceName, report);
            if (built == null)
                return FailPoliceBuild(report, "BuildOne(\"" + PoliceName + "\") failed");

            report.AppendLine();
            report.AppendLine("BuildOne: " + built);
            report.AppendLine();

            if (!PoliceBaseTexturesWired(report))
                return FailPoliceBuild(report, "base colour / normal texture wiring failed");
            if (!WirePackedMask(report))
                return FailPoliceBuild(report, "packed metallic mask wiring failed");
            if (!MeasureBuiltPrefab(report))
                return FailPoliceBuild(report, "built prefab measurement failed");
            if (!CreateOrUpdateTrafficCatalog(report))
                return FailPoliceBuild(report, "TrafficVehicleCatalog wiring failed");

            return WritePoliceReport(report, success: true);
        }

        /// <summary>
        ///     Verifies the six inputs before BuildOne, because BuildOne silently SKIPS a missing texture:
        ///     it would still build a prefab and report success with an untextured car. A missing input is a
        ///     copy-map mistake, so it fails here with the expected layout instead.
        /// </summary>
        private static bool PoliceInputsPresent(StringBuilder report)
        {
            var missing = 0;
            foreach (var path in PoliceInputPaths)
            {
                if (!File.Exists(path))
                {
                    report.AppendLine("MISSING " + path);
                    missing++;
                    continue;
                }

                if (AssetDatabase.LoadMainAssetAtPath(path) != null) continue;
                // The slot may have copied the files while the editor was open; make the import synchronous
                // instead of racing the asset pipeline (BuildOne loads these by AssetDatabase path).
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                if (AssetDatabase.LoadMainAssetAtPath(path) != null) continue;
                report.AppendLine("NOT IMPORTED " + path);
                missing++;
            }

            if (missing == 0) return true;

            report.AppendLine();
            report.AppendLine("The slot must copy the export with this rename map before running this job:");
            report.AppendLine("  Police_Interceptor_LOD[0-2].fbx            -> " + PoliceSourceRoot +
                              "/Police_Interceptor_LOD[0-2].fbx");
            report.AppendLine("  Police_Interceptor_basecolor.png           -> " + PoliceSourceRoot +
                              "/Textures/Police_Interceptor_BaseColor.png");
            report.AppendLine("  Police_Interceptor_normal.png              -> " + PoliceSourceRoot +
                              "/Textures/Police_Interceptor_Normal.png");
            report.AppendLine("  Police_Interceptor_MetallicSmoothness.png  -> " + PoliceMaskPath);
            return false;
        }

        /// <summary>
        ///     BuildOne's SetTexture SKIPS a texture that AssetDatabase cannot load, so a not-yet-imported PNG
        ///     would otherwise produce a successful but untextured car. This turns that into a named failure.
        /// </summary>
        private static bool PoliceBaseTexturesWired(StringBuilder report)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(PoliceMaterialPath);
            if (material == null)
            {
                report.AppendLine("MISSING material " + PoliceMaterialPath);
                return false;
            }

            var baseMap = material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null;
            var bumpMap = material.HasProperty("_BumpMap") ? material.GetTexture("_BumpMap") : null;
            report.AppendLine("base textures: _BaseMap=" + (baseMap != null ? baseMap.name : "<null>") +
                              " _BumpMap=" + (bumpMap != null ? bumpMap.name : "<null>"));
            if (baseMap != null && bumpMap != null) return true;

            report.AppendLine("BASE TEXTURE WIRING FAILED: reimport " + PoliceSourceRoot + "/Textures and rebuild");
            return false;
        }

        /// <summary>
        ///     Wires the packed mask the project's house material recipe deliberately leaves NULL.
        /// </summary>
        /// <remarks>
        ///     BuildMaterial's comment explains the convention: a VENDOR roughness map is not a Unity
        ///     smoothness map, so reading one raw makes every surface uniformly glossy. That reasoning does
        ///     not apply here - this mask was packed for URP (R = metallic, G = 1, A = smoothness), which is
        ///     exactly the layout <c>_MetallicGlossMap</c> reads, and BuildMaterial's own comment allows
        ///     wiring such a map.
        ///     <para>
        ///         The mask is DATA, not colour: sRGB import would gamma-decode the metallic channel before
        ///         the shader saw it, so the importer is switched off. URP multiplies the scalar
        ///         <c>_Smoothness</c> by the map's alpha, so the scalar stays 1 and the packed alpha drives
        ///         the surface; <c>_SmoothnessTextureChannel = 0</c> selects that metallic-alpha source.
        ///     </para>
        /// </remarks>
        private static bool WirePackedMask(StringBuilder report)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(PoliceMaterialPath);
            if (material == null)
            {
                report.AppendLine("MISSING material " + PoliceMaterialPath);
                return false;
            }

            var importer = AssetImporter.GetAtPath(PoliceMaskPath) as TextureImporter;
            if (importer == null)
            {
                // The slot may have just copied the PNG; make the import synchronous instead of racing it.
                AssetDatabase.ImportAsset(PoliceMaskPath, ImportAssetOptions.ForceSynchronousImport);
                importer = AssetImporter.GetAtPath(PoliceMaskPath) as TextureImporter;
            }

            if (importer == null)
            {
                report.AppendLine("MISSING texture importer " + PoliceMaskPath);
                return false;
            }

            // The A channel carries smoothness, and sRGB would decode the metallic R as colour, so both are
            // imported as raw data. alphaSource must be FromInput or the packed smoothness is dropped.
            var changed = false;
            if (importer.sRGBTexture) { importer.sRGBTexture = false; changed = true; }
            if (importer.alphaSource != TextureImporterAlphaSource.FromInput)
            {
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                changed = true;
            }

            if (changed) importer.SaveAndReimport();

            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(PoliceMaskPath);
            if (mask == null)
            {
                report.AppendLine("MISSING mask texture " + PoliceMaskPath);
                return false;
            }

            if (!material.HasProperty("_MetallicGlossMap"))
            {
                report.AppendLine("MATERIAL has no _MetallicGlossMap: " + PoliceMaterialPath);
                return false;
            }

            material.SetTexture("_MetallicGlossMap", mask);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            SetMaterialFloat(material, "_Metallic", 1f);
            SetMaterialFloat(material, "_Smoothness", 1f);
            SetMaterialFloat(material, "_Glossiness", 1f);
            SetMaterialFloat(material, "_SmoothnessTextureChannel", 0f);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();

            report.AppendLine("mask importer: sRGB=" + (importer.sRGBTexture ? "on" : "off") + " path=" + PoliceMaskPath);
            report.AppendLine("material wired: " + DescribeMaterial(material));
            return true;
        }

        private static void SetMaterialFloat(Material material, string property, float value)
        {
            if (material.HasProperty(property)) material.SetFloat(property, value);
        }

        private static string DescribeMaterial(Material material)
        {
            var mask = material.GetTexture("_MetallicGlossMap");
            return "shader=" + (material.shader != null ? material.shader.name : "<null>") +
                   " _MetallicGlossMap=" + (mask != null ? mask.name : "<null>") +
                   " _METALLICSPECGLOSSMAP=" + (material.IsKeywordEnabled("_METALLICSPECGLOSSMAP") ? "on" : "off") +
                   " _Metallic=" + FormatMaterialFloat(material, "_Metallic") +
                   " _Smoothness=" + FormatMaterialFloat(material, "_Smoothness") +
                   " _SmoothnessTextureChannel=" + FormatMaterialFloat(material, "_SmoothnessTextureChannel");
        }

        private static string FormatMaterialFloat(Material material, string property)
        {
            return material.HasProperty(property) ? material.GetFloat(property).ToString("F3") : "n/a";
        }

        /// <summary>Per-LOD renderer and triangle counts plus the built prefab's world bounds.</summary>
        private static bool MeasureBuiltPrefab(StringBuilder report)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PolicePrefabPath);
            if (prefab == null)
            {
                report.AppendLine("MISSING prefab " + PolicePrefabPath);
                return false;
            }

            var group = prefab.GetComponent<LODGroup>();
            if (group == null)
            {
                report.AppendLine("NO LODGroup on " + PolicePrefabPath);
                return false;
            }

            var lods = group.GetLODs();
            for (var i = 0; i < lods.Length; i++)
            {
                var renderers = lods[i].renderers;
                report.AppendLine(string.Format("LOD{0} renderers={1} tris={2}", i,
                    renderers != null ? renderers.Length : 0, CountTriangles(renderers)));
            }

            return MeasurePrefabBounds(prefab, report);
        }

        private static int CountTriangles(Renderer[] renderers)
        {
            var triangles = 0;
            if (renderers == null) return 0;
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                var mesh = SharedMesh(renderer);
                if (mesh == null) continue;
                for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                    triangles += (int)(mesh.GetIndexCount(submesh) / 3);
            }

            return triangles;
        }

        /// <summary>
        ///     Instantiates into an EMPTY additive scene so the numbers are the ones a consumer sees, then
        ///     tears it down. Nothing in the open scene is touched.
        /// </summary>
        private static bool MeasurePrefabBounds(GameObject prefab, StringBuilder report)
        {
            var scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            GameObject instance = null;
            try
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scratch);
                instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                if (!TryUnionBounds(instance.GetComponentsInChildren<Renderer>(true), out var bounds))
                {
                    report.AppendLine("NO RENDERERS in " + PolicePrefabPath);
                    return false;
                }

                report.AppendLine(string.Format(
                    "prefab bounds: size=({0:F3}, {1:F3}, {2:F3}) min.y={3:F4} max.y={4:F4}",
                    bounds.size.x, bounds.size.y, bounds.size.z, bounds.min.y, bounds.max.y));
                return true;
            }
            finally
            {
                if (instance != null) Object.DestroyImmediate(instance);
                EditorSceneManager.CloseScene(scratch, true);
            }
        }

        private static bool TryUnionBounds(Renderer[] renderers, out Bounds bounds)
        {
            bounds = new Bounds();
            var found = false;
            if (renderers == null) return false;
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else { bounds.Encapsulate(renderer.bounds); }
            }

            return found;
        }

        /// <summary>
        ///     Creates or updates the directed-vehicle catalog and re-reads it from disk, because a dangling
        ///     {fileID, guid} reference is exactly how the parked-car list rotted once (see PointOne).
        /// </summary>
        private static bool CreateOrUpdateTrafficCatalog(StringBuilder report)
        {
            EnsureFolder("Assets/Resources");
            EnsureFolder("Assets/Resources/World");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PolicePrefabPath);
            if (prefab == null)
            {
                report.AppendLine("MISSING prefab for catalog " + PolicePrefabPath);
                return false;
            }

            var catalog = AssetDatabase.LoadAssetAtPath<TrafficVehicleCatalog>(TrafficCatalogPath);
            var created = false;
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<TrafficVehicleCatalog>();
                AssetDatabase.CreateAsset(catalog, TrafficCatalogPath);
                created = true;
            }

            catalog.SetPoliceCarPrefab(prefab);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            var reread = AssetDatabase.LoadAssetAtPath<TrafficVehicleCatalog>(TrafficCatalogPath);
            var resolved = reread != null ? reread.PoliceCarPrefab : null;
            report.AppendLine((created ? "catalog CREATED " : "catalog UPDATED ") + TrafficCatalogPath);
            report.AppendLine("catalog policeCarPrefab=" + (resolved != null ? resolved.name : "<null>"));
            if (resolved != prefab)
            {
                report.AppendLine("CATALOG VERIFY FAILED: the reference did not round-trip");
                return false;
            }

            return true;
        }

        private static EditorJobResult FailPoliceBuild(StringBuilder report, string error)
        {
            return WritePoliceReport(report, success: false, error: error);
        }

        /// <summary>Always writes the report, including on failure - the file is the handshake.</summary>
        private static EditorJobResult WritePoliceReport(StringBuilder report, bool success, string error = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PoliceReportPath) ?? "artifacts/city");
            File.WriteAllText(PoliceReportPath, report.ToString());
            return success
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure(error + " - see " + PoliceReportPath, report.ToString());
        }
    }
}
#endif
