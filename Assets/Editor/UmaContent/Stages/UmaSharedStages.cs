#if UNITY_EDITOR
// UmaSharedStages.cs
// The three stages both families run: Ingest -> ValidateRig -> EnsureFolderLayout.
//
// These carry the traps that are invisible until they bite:
//
//  * animationType MUST be Generic, never Humanoid. Humanoid import builds an Avatar and REMAPS the
//    skeleton; UMA resolves a slot's bones by name (Animator.StringToHash), so a remapped bone yields a
//    slot that silently will not deform.
//  * isReadable MUST be true. UMA's own generator frees its mesh (markNotReadable defaults true) and a
//    freed mesh throws on every vertex read - the same class of failure on the ingest side.
//  * Bone validation is by NAME against UMA's real vocabulary. A first pass assumed Mecanim names and
//    reported a missing "Chest"; UMA's spine is Hips -> LowerBack -> Spine -> Spine1 -> Neck -> Head.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    // ------------------------------------------------------------------ Ingest

    /// <summary>Copies the artist's FBX into the item folder and imports it with UMA-safe settings.</summary>
    public sealed class UmaIngestStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.Ingest;

        public void Execute(UmaContentContext context)
        {
            context.Section("Ingest");

            if (string.IsNullOrEmpty(context.InboxSourcePath) || !File.Exists(context.InboxSourcePath))
            {
                context.Fail("inbox source not found: " + (context.InboxSourcePath ?? "(null)"));
                return;
            }

            var modelFolder = context.ItemFolder + "/Model";
            UmaFolderUtility.EnsureFolder(modelFolder);

            var fileName = Path.GetFileName(context.InboxSourcePath);
            var relativeTarget = modelFolder + "/" + fileName;
            var absoluteTarget = UmaFolderUtility.ToAbsolute(relativeTarget);

            Directory.CreateDirectory(Path.GetDirectoryName(absoluteTarget) ?? absoluteTarget);
            File.Copy(context.InboxSourcePath, absoluteTarget, overwrite: true);

            AssetDatabase.ImportAsset(relativeTarget, ImportAssetOptions.ForceSynchronousImport);

            var importer = AssetImporter.GetAtPath(relativeTarget) as ModelImporter;
            if (importer == null)
            {
                context.Fail("no ModelImporter for " + relativeTarget);
                return;
            }

            importer.animationType = ModelImporterAnimationType.Generic;
            importer.importAnimation = false;
            importer.importBlendShapes = false;
            importer.isReadable = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;

            // FILE SCALE IS DECIDED BY WHAT CONSUMES THE MESH, and the two branches need OPPOSITE answers.
            // This is not a preference - it decides the space the vertices land in.
            //
            // GARMENTS: must be OFF. Measured on the exported TestShirt.fbx: with the default
            // (useFileScale=true, fileScale=0.01) Unity divides the mesh-local vertices by 100 and compensates
            // with a x100 node scale, so sharedMesh.vertices arrived at size (0.0061, 0.0038, 0.0075). With it
            // off, the exact same file reads back as (0.6097, 0.3798, 0.7489) - metres, matching Blender. That
            // matters because UmaAlignBindPosesStage REPLACES every bindpose with the RACE's, and UMA's race
            // bindposes are authored in metres (its shipped FemaleTshirt01 sits at z 1.099..1.693). Pair
            // metre-scale bindposes with 1/100-scale vertices and the garment smears, reported as
            // "worstBindPoseDelta before=2.198087". The x100 on the armature and mesh NODES is harmless for a
            // garment because UMA consumes only vertices, boneWeights and bindposes and never the node
            // transforms.
            //
            // WEAPONS: must be ON, for exactly the reason the garment case is off. A weapon is a plain
            // GameObject on an equip prefab, so its SIZE COMES FROM THE NODE SCALE, which is the thing a
            // garment discards. Turning it off divides the mesh by 100 and leaves nothing to restore it:
            // MEASURED, all 14 weapons landed 100x too large - a Glock 19 m and a 50_Cal 145 m long, a rifle
            // the size of a city block on screen. With it on, fileScale=0.01 and the FBX's metre geometry
            // agree, and the mesh reads its true size (Glock 0.190, 50_Cal 1.450).
            var keepFileScale = context.Kind == UmaContentKind.Weapon;
            importer.useFileScale = keepFileScale ? true : false;

            // GLOBAL SCALE IS PINNED TO 1 EITHER WAY: it is a multiplier Unity keeps ON THE IMPORTER, so it
            // survives our copy-and-reimport and is not a property of the file. The weapon models were
            // imported by MeshyImportPipelineRunner, which sets globalScale = 100 to compensate for a
            // file-scale problem; measured, that left 50_Cal 190.98 m long in Unity while the same FBX
            // measures 1.90984 m in Blender. Garments never showed this because they arrived as fresh files
            // at the default 1 - an item whose model is replaced in place would otherwise be scaled 100x by an
            // importer setting nobody re-reads.
            var previousGlobalScale = importer.globalScale;
            importer.globalScale = 1f;
            if (!Mathf.Approximately(previousGlobalScale, 1f))
                context.Line("globalScale was " + previousGlobalScale.ToString("F4") + ", pinned to 1 so the model imports in metres");

            importer.SaveAndReimport();

            context.ModelAssetPath = relativeTarget;
            context.Line("imported " + relativeTarget);
            context.Line("importer: animationType=Generic importAnimation=false isReadable=true " +
                         "useFileScale=" + importer.useFileScale +
                         (keepFileScale ? " (weapon: node scale carries the size)" : " (garment: mesh-local stays in metres)") +
                         " fileScale=" + importer.fileScale.ToString("F4"));
        }
    }

    // ------------------------------------------------------------------ ValidateRig

    /// <summary>Checks the imported rig can actually be bound: bones by name, weights, one armature.</summary>
    public sealed class UmaValidateRigStage : IUmaContentStage
    {
        /// <summary>
        ///     Bones a UMA slot must resolve. These are UMA's names, read off a generated body - there is
        ///     NO "Chest" bone; the spine chain is Hips -> LowerBack -> Spine -> Spine1 -> Neck -> Head.
        /// </summary>
        private static readonly string[] RequiredBones =
        {
            "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head",
            "LeftShoulder", "LeftArm", "RightShoulder", "RightArm",
            "LeftUpLeg", "RightUpLeg"
        };

        public UmaContentStageId Id => UmaContentStageId.ValidateRig;

        public void Execute(UmaContentContext context)
        {
            context.Section("ValidateRig");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(context.ModelAssetPath);
            if (prefab == null)
            {
                context.Fail("imported asset has no GameObject: " + context.ModelAssetPath);
                return;
            }

            var renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            if (renderers == null || renderers.Length == 0)
            {
                // A WEAPON IS USUALLY A STATIC MESH AND NEEDS NO RIG. It attaches to a socket resolved
                // through the humanoid Avatar, so there are no bones to validate. Requiring a
                // SkinnedMeshRenderer here would fail every sword and rifle in the project.
                if (context.Kind == UmaContentKind.Weapon)
                {
                    context.Line("static mesh (no SkinnedMeshRenderer); rig validation not applicable to weapons.");
                    return;
                }

                context.Fail("no SkinnedMeshRenderer in " + context.ModelAssetPath);
                return;
            }

            if (renderers.Length > 1)
            {
                // Not fatal, but the pipeline assumes a single skinned mesh per item.
                context.Line("WARNING " + renderers.Length + " SkinnedMeshRenderers found; using the first.");
            }

            var renderer = renderers[0];
            var mesh = renderer.sharedMesh;
            if (mesh == null)
            {
                context.Fail("SkinnedMeshRenderer has no mesh.");
                return;
            }

            context.Line("mesh=" + renderer.name + " verts=" + mesh.vertexCount +
                         " bones=" + (renderer.bones != null ? renderer.bones.Length : 0));

            var missing = new List<string>();
            for (var i = 0; i < RequiredBones.Length; i++)
            {
                if (!HasBone(renderer, RequiredBones[i]))
                    missing.Add(RequiredBones[i]);
            }

            if (missing.Count > 0)
            {
                context.Fail("rig is missing " + missing.Count + " required UMA bone(s): " +
                             string.Join(", ", missing));
                return;
            }

            if (!mesh.isReadable)
            {
                context.Fail("mesh is not readable - the importer's isReadable must be true.");
                return;
            }

            var weighted = CountWeighted(mesh);
            if (weighted < mesh.vertexCount)
            {
                context.Fail((mesh.vertexCount - weighted) + " of " + mesh.vertexCount +
                             " vertices carry no bone weight; they would collapse to the origin.");
                return;
            }

            context.Line("rig OK: all " + RequiredBones.Length + " required bones present, " +
                         weighted + "/" + mesh.vertexCount + " vertices weighted");
        }

        private static bool HasBone(SkinnedMeshRenderer renderer, string boneName)
        {
            var bones = renderer.bones;
            if (bones == null) return false;

            for (var i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && bones[i].name == boneName)
                    return true;
            }

            return false;
        }

        private static int CountWeighted(Mesh mesh)
        {
            var weights = mesh.boneWeights;
            if (weights == null) return 0;

            var count = 0;
            for (var i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                if (w.weight0 > 0f || w.weight1 > 0f || w.weight2 > 0f || w.weight3 > 0f)
                    count++;
            }

            return count;
        }
    }

    // ------------------------------------------------------------------ EnsureFolderLayout

    /// <summary>
    ///     Creates the canonical per-item folder layout and records it on the context.
    ///     One folder per item, so an item's model, materials, data, UMA assets, icon and wrapper are
    ///     never scattered.
    /// </summary>
    public sealed class UmaEnsureFolderLayoutStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.EnsureFolderLayout;

        public void Execute(UmaContentContext context)
        {
            context.Section("EnsureFolderLayout");

            // Validate the category before creating anything under it.
            if (context.Kind == UmaContentKind.Clothing)
            {
                if (!UmaContentPipelineRegistry.IsWardrobeSlotOnAllRaces(context.Category, out var reason))
                {
                    context.Fail("clothing category '" + context.Category + "' " + reason);
                    return;
                }
            }
            else if (!UmaContentPipelineRegistry.IsWeaponCategory(context.Category, out var weaponReason))
            {
                // Caught here rather than at BuildWeaponItem, so a typo does not first create a stray
                // folder tree that then has to be cleaned up.
                context.Fail("weapon category '" + context.Category + "' " + weaponReason);
                return;
            }

            context.ItemFolder = context.Kind == UmaContentKind.Clothing
                ? UmaContentPipelineRegistry.ClothingItemFolder(context.Category, context.ItemName)
                : UmaContentPipelineRegistry.WeaponItemFolder(context.Category, context.ItemName);

            UmaFolderUtility.EnsureFolder(context.ItemFolder);

            var subfolders = UmaContentPipelineRegistry.ItemSubfolders;
            for (var i = 0; i < subfolders.Length; i++)
                UmaFolderUtility.EnsureFolder(context.ItemFolder + "/" + subfolders[i]);

            if (context.Kind == UmaContentKind.Clothing)
            {
                UmaFolderUtility.EnsureFolder(
                    context.ItemFolder + "/" + UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName));
            }

            context.Line("itemFolder=" + context.ItemFolder);
        }
    }

    // ------------------------------------------------------------------ utility

    /// <summary>AssetDatabase folder helpers. <c>CreateFolder</c> only makes one level at a time.</summary>
    internal static class UmaFolderUtility
    {
        public static void EnsureFolder(string assetFolderPath)
        {
            if (string.IsNullOrEmpty(assetFolderPath) || AssetDatabase.IsValidFolder(assetFolderPath))
                return;

            var parts = assetFolderPath.Replace('\\', '/').Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        public static string ToAbsolute(string assetRelativePath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath);
            var root = projectRoot != null ? projectRoot.FullName : Application.dataPath;
            return Path.Combine(root, assetRelativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
#endif
