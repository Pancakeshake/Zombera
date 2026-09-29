#if UNITY_EDITOR
// TerrainTreeSizeVariantTool.cs
// Builds size-class variants of the wilderness Terrain tree prototypes, with the UVs scaled to match the
// geometry so a bigger tree keeps the same texel density instead of stretching its bark.
//
// WHY VARIANTS AT ALL. A Terrain tree instance carries only position, widthScale, heightScale, rotation and
// colour (TreeInstance), so there is NO per-instance UV control. Scaling an instance up therefore stretches
// its texture no matter what the placer does, and the profile's ScaleRange could never give both size
// VARIETY and correct texture density. The only place the UVs can be corrected is the mesh, which means one
// prefab per size class.
//
// HOW THE UVS STAY CORRECT. Vertices are multiplied by s (the tree is s times bigger in local space) and UVs
// are multiplied by the same s. Surface length and UV range both grow by s, so texels-per-metre is unchanged.
// That is only legitimate when the texture wraps - UVs past 1 must tile, not clamp - so each renderer's
// material is checked: bark uses T_Oak_bark_3_Color with Repeat and is scaled; the bush uses
// T_Foliage_Atlas_Albedo with Clamp, which is an ATLAS, and scaling its UVs would smear across atlas cells,
// so those keep their UVs and only the geometry scales. The report says which happened per renderer.
//
// WHY THE SOURCE MODELS ARE TOUCHED AT ALL. Every tree mesh ships readable=False (it is an FBX import
// setting), so there is nothing to read. Read/Write is switched on only for the duration of the bake and
// switched back off afterwards, so the shipped project keeps its memory profile - a permanently readable
// copy of every tree mesh would be pure waste since the variants own their own baked copies.
//
// The LOD threshold is recomputed for each variant from its NEW bounds, using the same metre-based resolver
// as every other cull distance in the project, so a bigger tree still culls at the same distance.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Bakes size-class Terrain tree variants with UVs matched to the scaled geometry.</summary>
    public static class TerrainTreeSizeVariantTool
    {
        private const string SourceFolder = "Assets/03_ThirdParty/_ZomberaFixes/TerrainTreeLods";

        /// <summary>Cull distance every variant is retargeted to, matching the base prototypes.</summary>
        private const float CullMeters = 2000f;

        /// <summary>
        ///     Size classes to bake. The base prefab is the 1.0 class, so these are "large" and "huge"; the
        ///     profile then mixes them at their own densities.
        /// </summary>
        private static readonly float[] SizeMultipliers = { 1.6f, 2.3f };

        /// <summary>Parts this tool must not treat as a size variant of itself.</summary>
        private const string VariantSuffixPrefix = "_Size";

        private const int MaxPrefabsPerRun = 40;

        public static string QueueBuildSizeVariants()
        {
            if (EditorJobQueue.TryBegin("build terrain tree size variants", Run, out var error))
                return "QUEUED 'build terrain tree size variants' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        private static EditorJobResult Run()
        {
            if (!AssetDatabase.IsValidFolder(SourceFolder))
                return EditorJobResult.Failure("source folder not found: " + SourceFolder);

            var report = new StringBuilder();
            var sourcePaths = CollectBasePrefabPaths();
            if (sourcePaths.Count == 0)
                return EditorJobResult.Failure("no base Terrain tree prefabs found in " + SourceFolder);

            report.AppendLine("base prefabs=" + sourcePaths.Count);

            var modelsToRestore = new HashSet<string>();
            try
            {
                EnableReadWriteOnSourceModels(sourcePaths, modelsToRestore, report);

                var built = 0;
                var failed = 0;
                for (var i = 0; i < sourcePaths.Count && i < MaxPrefabsPerRun; i++)
                {
                    for (var m = 0; m < SizeMultipliers.Length; m++)
                    {
                        if (BuildVariant(sourcePaths[i], SizeMultipliers[m], report))
                            built++;
                        else
                            failed++;
                    }
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                report.AppendLine();
                report.AppendLine("variantsBuilt=" + built + " failed=" + failed);
                return failed == 0
                    ? EditorJobResult.Success(report.ToString())
                    : EditorJobResult.Failure(failed + " variant(s) failed", report.ToString());
            }
            finally
            {
                RestoreReadWrite(modelsToRestore, report);
            }
        }

        private static List<string> CollectBasePrefabPaths()
        {
            var paths = new List<string>();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { SourceFolder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                // Skip anything this tool produced, or a second run would build variants of variants.
                var name = path.Substring(path.LastIndexOf('/') + 1);
                if (name.Contains(VariantSuffixPrefix))
                    continue;

                paths.Add(path);
            }

            paths.Sort(System.StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static void EnableReadWriteOnSourceModels(
            List<string> prefabPaths, HashSet<string> touched, StringBuilder report)
        {
            for (var i = 0; i < prefabPaths.Count; i++)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPaths[i]);
                if (go == null)
                    continue;

                foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                {
                    var filter = renderer.GetComponent<MeshFilter>();
                    var mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh == null || mesh.isReadable)
                        continue;

                    var modelPath = AssetDatabase.GetAssetPath(mesh);
                    if (string.IsNullOrWhiteSpace(modelPath) || !touched.Add(modelPath))
                        continue;

                    if (AssetImporter.GetAtPath(modelPath) is ModelImporter importer)
                    {
                        // Re-import with readable data so the vertices can be read ONCE, below.
                        importer.isReadable = true;
                        importer.SaveAndReimport();
                        report.AppendLine("   enabled Read/Write on " + modelPath);
                    }
                    else
                    {
                        report.AppendLine("   WARNING: no ModelImporter for " + modelPath + " - mesh stays unreadable");
                    }
                }
            }
        }

        private static void RestoreReadWrite(HashSet<string> touched, StringBuilder report)
        {
            var restored = 0;
            foreach (var modelPath in touched)
            {
                if (AssetImporter.GetAtPath(modelPath) is ModelImporter importer && importer.isReadable)
                {
                    importer.isReadable = false;
                    importer.SaveAndReimport();
                    restored++;
                }
            }

            if (restored > 0)
                report.AppendLine("restored Read/Write=false on " + restored + " model(s)");
        }

        private static bool BuildVariant(string sourcePath, float multiplier, StringBuilder report)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (source == null)
                return false;

            var className = VariantSuffixPrefix + Mathf.RoundToInt(multiplier * 10f);
            var variantName = source.name + className;
            var variantPath = SourceFolder + "/" + variantName + ".prefab";

            GameObject root = null;
            var createdMeshes = new List<Mesh>();
            try
            {
                root = PrefabUtility.LoadPrefabContents(sourcePath);
                if (root == null)
                {
                    report.AppendLine(variantPath + ": could not load source prefab contents");
                    return false;
                }

                root.name = variantName;

                // MUST happen here, not only in FixTerrainTreeSoftOcclusionWarning. This method re-saves prefab
                // CONTENTS, which collapses the intermediate TerrainLod variant, so a size class ends up
                // inheriting straight from the third-party model prefab - and would pick the model's MeshCollider
                // back up even though the base prototypes had it stripped. See TerrainTreeColliderSanitizer.
                var strippedColliders = TerrainTreeColliderSanitizer.StripUnsupportedColliders(root);

                var renderers = root.GetComponentsInChildren<MeshFilter>(true);
                var scaledCount = 0;
                var uvScaled = 0;
                var uvSkipped = 0;
                for (var i = 0; i < renderers.Length; i++)
                {
                    var filter = renderers[i];
                    if (filter == null || filter.sharedMesh == null)
                        continue;

                    var renderer = filter.GetComponent<Renderer>();
                    var material = renderer != null ? renderer.sharedMaterial : null;
                    var scaleUvs = TextureTiles(material);

                    var clone = BuildScaledMesh(filter.sharedMesh, multiplier, scaleUvs);
                    if (clone == null)
                        continue;

                    filter.sharedMesh = clone;
                    createdMeshes.Add(clone);
                    scaledCount++;
                    if (scaleUvs)
                        uvScaled++;
                    else
                        uvSkipped++;
                }

                if (scaledCount == 0)
                {
                    report.AppendLine(variantPath + ": no meshes could be scaled");
                    return false;
                }

                RebuildCullThreshold(root);

                PrefabUtility.SaveAsPrefabAsset(root, variantPath);
                for (var i = 0; i < createdMeshes.Count; i++)
                {
                    createdMeshes[i].hideFlags = HideFlags.None;
                    AssetDatabase.AddObjectToAsset(createdMeshes[i], variantPath);
                }

                PrefabUtility.SaveAsPrefabAsset(root, variantPath);
                report.AppendLine("  " + variantName + ": meshes=" + scaledCount + " uvScaled=" + uvScaled +
                                  " uvKept=" + uvSkipped + " strippedColliders=" + strippedColliders +
                                  " (atlas/clamp textures keep their UVs)");
                return true;
            }
            catch (System.Exception exception)
            {
                report.AppendLine(variantPath + ": EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                return false;
            }
            finally
            {
                if (root != null)
                    PrefabUtility.UnloadPrefabContents(root);

                // Meshes that made it into the asset are owned by it now; drop any that did not.
                for (var i = 0; i < createdMeshes.Count; i++)
                {
                    var mesh = createdMeshes[i];
                    if (mesh != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(mesh)))
                        Object.DestroyImmediate(mesh);
                }
            }
        }

        /// <summary>
        ///     True when the material's main texture may be sampled outside [0,1], which is what makes UV
        ///     scaling legal. A Clamp texture is normally an atlas, where scaling walks into neighbouring
        ///     cells and smears.
        /// </summary>
        private static bool TextureTiles(Material material)
        {
            if (material == null)
                return false;

            var texture = material.mainTexture;
            if (texture == null)
                return false;

            return texture.wrapMode == TextureWrapMode.Repeat || texture.wrapMode == TextureWrapMode.Mirror;
        }

        private static Mesh BuildScaledMesh(Mesh source, float multiplier, bool scaleUvs)
        {
            if (source == null || !source.isReadable)
                return null;

            var clone = Object.Instantiate(source);
            clone.name = source.name + "_x" + Mathf.RoundToInt(multiplier * 10f);

            var vertices = clone.vertices;
            for (var i = 0; i < vertices.Length; i++)
                vertices[i] *= multiplier;
            clone.vertices = vertices;

            if (scaleUvs)
            {
                // Same factor as the geometry, so texels-per-metre is unchanged. Safe only because
                // TextureTiles said this texture repeats.
                var uvs = clone.uv;
                for (var i = 0; i < uvs.Length; i++)
                    uvs[i] *= multiplier;
                clone.uv = uvs;
            }

            clone.RecalculateBounds();
            return clone;
        }

        /// <summary>
        ///     Rewrites each LODGroup's LAST threshold from the variant's new bounds, so a bigger tree culls at
        ///     the same distance rather than proportionally further out.
        /// </summary>
        private static void RebuildCullThreshold(GameObject root)
        {
            var groups = root.GetComponentsInChildren<LODGroup>(true);
            for (var g = 0; g < groups.Length; g++)
            {
                var group = groups[g];
                if (group == null)
                    continue;

                var lods = group.GetLODs();
                if (lods.Length == 0)
                    continue;

                // A nested chain keeps its authored mesh-switch levels; only the outermost group culls.
                if (group.gameObject != root && root.GetComponent<LODGroup>() != null)
                    continue;

                group.RecalculateBounds();
                var lastIndex = lods.Length - 1;
                var threshold = CitySmallPropCullTool.ResolveCullThreshold(group.size, CullMeters);
                if (lastIndex > 0 && threshold >= lods[lastIndex - 1].screenRelativeTransitionHeight)
                    threshold = lods[lastIndex - 1].screenRelativeTransitionHeight * 0.95f;

                lods[lastIndex].screenRelativeTransitionHeight = threshold;
                group.SetLODs(lods);
                group.RecalculateBounds();
            }
        }
    }
}
#endif
