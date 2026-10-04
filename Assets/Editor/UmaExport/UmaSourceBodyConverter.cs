#if UNITY_EDITOR
// UmaSourceBodyConverter.cs
// Converts UMA's OWN source body FBX from ASCII to BINARY, so Blender can open it.
//
// WHY THIS REPLACES EXPORTING A GENERATED AVATAR: UMA ships the authored bodies at
//   Assets/UMA/Content/Core/HumanMale/FBX/Male_Unified.fbx
//   Assets/UMA/Content/Core/HumanFemale/FBX/Female_Unified.fbx
// They are the real thing - one complete skeleton, authored in T-pose, real skin weights. But both are
// ASCII FBX, and Blender's importer explicitly REJECTS ASCII ("ASCII FBX files are not supported"; see
// io_scene_fbx/import_fbx.py, which detects and refuses it). Unity reads ASCII FBX fine and its FBX
// Exporter writes BINARY, so Unity is used here purely as a format converter.
//
// WHY NOT UmaRaceBodyExporter: that tool BUILDS a UMA avatar and re-exports it, which is what creates
// every hard problem in this pipeline - the generated skeleton is posed away from its bindpose (UMA applies
// DNA by rotating bones), and SkinnedMeshRenderer.bones holds only the DEFORMING bones so the non-deforming
// ancestors have to be re-appended afterwards. Two repairs in two different coordinate spaces produced a
// rig drawn as a spiky ball with 56 bones up to 2.6 m from their own children. None of that exists on this
// path: there is no generation step, so there is nothing to reset and nothing to re-append.
//
// READ-ONLY ON Assets/UMA/. Output goes to artifacts/. See docs/uma-content-pipeline.md.
//
// WHAT THIS DOES AND DOES NOT FIX - measured on Male_Unified_binary.fbx imported into Blender 5.1:
//   FIXED  : the rig arrives as ONE armature of 153 bones in a single, coherent, standing frame. The
//            generated-avatar path needed EnsureSingleSkeletonRoot and ResetSkeletonToBindPose to get
//            anywhere near this, and those two repairs disagreed about coordinate space.
//   NOT FIXED: bone LENGTHS. Unity's Transform has no such concept, so the authored lengths in the ASCII
//            file are discarded on import and cannot be written back on export. Blender then invents a tail
//            for every bone without exactly one child - 93 of 153 here, median 3.3 m and max 29.7 m on a
//            1.85 m body. It is cosmetic (skinning uses bindposes, not length) but it makes the rig unusable
//            to look at, and it is why a Blender-side tail repair is still required after import.
//            Carrying the authored lengths across needs a real FBX converter, with Unity OUT of the path.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Formats.Fbx.Exporter;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>Queues a job that re-exports UMA's ASCII source bodies as binary FBX for Blender.</summary>
    public static class UmaSourceBodyConverter
    {
        public const string OutputRelativeDir = "artifacts/uma-export/source";

        /// <summary>UMA's authored bodies, in source form. ASCII FBX - Blender cannot read them as-is.</summary>
        public static readonly string[] SourcePaths =
        {
            "Assets/UMA/Content/Core/HumanMale/FBX/Male_Unified.fbx",
            "Assets/UMA/Content/Core/HumanFemale/FBX/Female_Unified.fbx"
        };

        /// <summary>
        ///     Parameterless MCP/console entry point. Queues only - the job does the work, because a
        ///     re-export of a 2 MB model is not something an MCP call may sit on (AGENTS.md section 9).
        /// </summary>
        public static string QueueConvert()
        {
            return EditorJobQueue.TryBegin("uma-source-body-convert", Run, out var error)
                ? "queued"
                : "refused: " + error;
        }

        [MenuItem("Zombera/Content/Convert UMA Source Body — ASCII FBX to Binary", priority = 1103)]
        private static void MenuConvert()
        {
            if (!EditorJobQueue.TryBegin("uma-source-body-convert", Run, out var error))
                global::UnityEngine.Debug.LogWarning("[UmaSourceBodyConverter] refused: " + error);
        }

        private static EditorJobResult Run()
        {
            var report = new StringBuilder();
            var outDir = AbsoluteOutputDir();

            report.AppendLine("outputDir=" + outDir);
            Directory.CreateDirectory(outDir);

            // Nothing here touches the open scene beyond one DontSave temp root, destroyed in the finally -
            // the same discipline UmaRaceBodyExporter uses, so a run can never dirty or save a scene.
            var tempRoot = new GameObject("~UmaSourceBodyConvert");
            tempRoot.hideFlags = HideFlags.DontSave;

            var converted = 0;
            try
            {
                for (var i = 0; i < SourcePaths.Length; i++)
                {
                    if (ConvertOne(SourcePaths[i], outDir, tempRoot, report))
                        converted++;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempRoot);
            }

            WriteReport(outDir, report);

            return converted == SourcePaths.Length
                ? EditorJobResult.Success(
                    converted + " of " + SourcePaths.Length + " body/bodies converted.\n" + report)
                : EditorJobResult.Failure(
                    (SourcePaths.Length - converted) + " of " + SourcePaths.Length + " conversion(s) failed.",
                    report.ToString());
        }

        private static bool ConvertOne(string sourcePath, string outDir, GameObject tempRoot, StringBuilder report)
        {
            report.AppendLine();
            report.AppendLine("--- " + sourcePath + " ---");

            var assetRoot = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (assetRoot == null)
            {
                report.AppendLine("FAILED no GameObject at that path - is the model imported?");
                return false;
            }

            DescribeImportedRig(assetRoot, report);

            var instance = UnityEngine.Object.Instantiate(assetRoot, tempRoot.transform, false);
            instance.name = Path.GetFileNameWithoutExtension(sourcePath);
            instance.hideFlags = HideFlags.DontSave;

            try
            {
                var outputPath = Path.Combine(outDir, instance.name + "_binary.fbx");
                var exported = ExportBinary(outputPath, instance);
                report.AppendLine("exported=" + (exported ?? "(null)"));

                if (string.IsNullOrEmpty(exported) || !File.Exists(exported))
                {
                    report.AppendLine("FAILED the FBX Exporter returned no file.");
                    return false;
                }

                report.AppendLine("bytes=" + new FileInfo(exported).Length.ToString(CultureInfo.InvariantCulture));
                return true;
            }
            catch (Exception exception)
            {
                report.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                report.AppendLine(exception.StackTrace ?? "(no stack)");
                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        ///     Reports the properties that decided the generated-avatar design. <c>roots</c> counts entries of
        ///     <c>SkinnedMeshRenderer.bones</c> whose parent is NOT itself in the array - the skin-joint set,
        ///     which omits non-deforming ancestors.
        ///     <para>
        ///     MEASURED, and it refuted the guess this comment first carried: the source bodies score
        ///     <b>roots=37</b> and <b>36</b>, not 1, and yet Blender still receives ONE armature. So this
        ///     metric does NOT predict the armature count - Unity's FBX Exporter walks the whole transform
        ///     hierarchy (159 transforms here), not just the skin joints, and the exported rig came through as
        ///     a single 153-bone armature. Read it as a property of the skin data, nothing more.
        ///     </para>
        /// </summary>
        private static void DescribeImportedRig(GameObject root, StringBuilder report)
        {
            var transforms = root.GetComponentsInChildren<Transform>(true);
            var skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            report.AppendLine("transforms=" + transforms.Length + "  skinnedRenderers=" + skinned.Length);

            var totalBones = 0;
            for (var i = 0; i < skinned.Length; i++)
            {
                var smr = skinned[i];
                if (smr == null)
                    continue;

                var mesh = smr.sharedMesh;
                var bones = smr.bones;
                var count = bones != null ? bones.Length : 0;
                totalBones += count;

                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "  [{0}] {1} verts={2} bones={3} bindposes={4} weightedVerts={5} rootBone={6} roots={7} lossyScale={8}",
                    i, smr.name,
                    mesh != null ? mesh.vertexCount : -1,
                    count,
                    mesh != null && mesh.bindposes != null ? mesh.bindposes.Length : 0,
                    CountWeighted(mesh),
                    smr.rootBone != null ? smr.rootBone.name : "(null)",
                    CountArmatureRoots(bones),
                    smr.transform.lossyScale.ToString("F4")));
            }

            report.AppendLine("totalBones=" + totalBones);
        }

        /// <summary>Bones whose parent is not one of the bones - the count that must stay at 1.</summary>
        private static int CountArmatureRoots(Transform[] bones)
        {
            if (bones == null || bones.Length == 0)
                return 0;

            var known = new HashSet<Transform>(bones);
            var roots = 0;

            for (var i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && (bones[i].parent == null || !known.Contains(bones[i].parent)))
                    roots++;
            }

            return roots;
        }

        private static int CountWeighted(Mesh mesh)
        {
            if (mesh == null || !mesh.isReadable)
                return -1;

            var weights = mesh.boneWeights;
            if (weights == null || weights.Length == 0)
                return -1;

            var weighted = 0;
            for (var i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                if (w.weight0 > 0f || w.weight1 > 0f || w.weight2 > 0f || w.weight3 > 0f)
                    weighted++;
            }

            return weighted;
        }

        private static string ExportBinary(string path, GameObject root)
        {
            var options = new ExportModelOptions
            {
                ModelAnimIncludeOption = Include.Model,
                ObjectPosition = ObjectPosition.LocalCentered,
                // The whole point: ASCII in, BINARY out. Blender refuses the former and reads the latter.
                ExportFormat = ExportFormat.Binary
            };

            return ModelExporter.ExportObject(path, root, options);
        }

        private static string AbsoluteOutputDir()
        {
            var parent = Directory.GetParent(Application.dataPath);
            var projectRoot = parent != null ? parent.FullName : Application.dataPath;
            return Path.Combine(projectRoot, OutputRelativeDir.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void WriteReport(string outDir, StringBuilder report)
        {
            try
            {
                File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                global::UnityEngine.Debug.LogWarning(
                    "[UmaSourceBodyConverter] could not write report: " + exception.Message);
            }
        }
    }
}
#endif
