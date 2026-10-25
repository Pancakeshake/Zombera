#if UNITY_EDITOR
// UmaRaceBodyExporter.cs
// Exports a UMA race's BASE BODY - assembled mesh + UMA skeleton + skin weights + bindposes - to FBX, so it
// can be opened in Blender as the fit-and-skin reference for authoring UMA clothing.
//
// WHY NOT UMA's OWN EXPORTER: `UMA/Export OBJ` (UMAObjExporter.cs) calls BakeMesh on renderer 0 and writes a
// STATIC mesh - no armature, no bone weights, no bindposes - and only the first renderer. A garment fitted to
// that cannot be skinned to UMA's rig, which is the entire point. It is a dead end for clothing.
//
// WHY THIS IS SYNCHRONOUS: `UMAGeneratorBuiltin.GenerateSingleUMA(UMAData, bool)` runs the whole build
// (validate -> mesh preprocess -> textures -> mesh -> skeleton -> blendshapes) in ONE call, so the entire
// export fits inside a single EditorJobQueue job with no frame boundary. That matters because EditorJobQueue
// takes a synchronous Func<EditorJobResult> - see AGENTS.md section 9.
//
// THE ONE SWITCH THAT MATTERS: UMA frees the CPU-side mesh by default. DynamicCharacterAvatar.markNotReadable
// defaults to TRUE, and UMADefaultMeshCombiner calls sharedMesh.UploadMeshData(markNotReadable), which drops
// the readable copy. Every vertex/weight read after that throws and the FBX comes out empty, so the avatar is
// configured with markNotReadable = false before it is built.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.Formats.Fbx.Exporter;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>
    ///     Queues an editor job that exports one or more UMA races as skinned FBX bodies for Blender.
    /// </summary>
    public static class UmaRaceBodyExporter
    {
        public const string OutputRelativeDir = "artifacts/uma-export";

        /// <summary>The two races the game actually spawns. See CharacterCreatorProfileSyncHelper.</summary>
        public static readonly string[] PlayableRaces = { "HumanMale", "HumanFemale" };

        public static string OutputDirectory =>
            Path.Combine(ProjectRoot, OutputRelativeDir.Replace('/', Path.DirectorySeparatorChar));

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        /// <summary>
        ///     Queues the export and returns immediately. A null or empty <paramref name="races"/> exports
        ///     <see cref="PlayableRaces"/>.
        /// </summary>
        public static bool Queue(string[] races, out string error)
        {
            var target = races == null || races.Length == 0 ? PlayableRaces : races;
            return EditorJobQueue.TryBegin("uma-race-body-export", () => Run(target), out error);
        }

        public static bool Queue(out string error) => Queue(null, out error);

        /// <summary>
        ///     Parameterless entry point for MCP <c>reflection-method-call</c>. An <c>out</c> parameter cannot be
        ///     serialized by the reflector, so the queueing surface is exposed as a plain string-returning call -
        ///     which also keeps the MCP request itself trivial (it only queues; the job does the work).
        /// </summary>
        public static string QueuePlayableRaces()
        {
            return Queue(null, out var error) ? "queued" : "refused: " + error;
        }

        /// <summary>
        ///     Exports the same bodies with <see cref="EnsureSingleSkeletonRoot"/> DISABLED, to a
        ///     <c>_nofix</c> suffix, so the two rigs can be compared side by side.
        ///     <para>
        ///     This exists because counting bones and weighted vertices does NOT prove a rig deforms correctly:
        ///     the fixed export imported as one armature with 100% of vertices weighted and still rendered with
        ///     a spiked head and a collapsed arm. A geometric A/B is the only way to attribute that.
        ///     </para>
        /// </summary>
        public static string QueueRawWithoutSkeletonFix()
        {
            return EditorJobQueue.TryBegin(
                "uma-race-body-export-nofix",
                () => Run(PlayableRaces, fixSkeletonRoot: false, fileSuffix: "_nofix"),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static EditorJobResult Run(string[] races, bool fixSkeletonRoot = true, string fileSuffix = "")
        {
            var report = new StringBuilder();
            var outDir = OutputDirectory;
            Directory.CreateDirectory(outDir);

            report.AppendLine("outputDir=" + outDir);
            report.AppendLine("races=" + string.Join(",", races));
            report.AppendLine("fixSkeletonRoot=" + fixSkeletonRoot + " fileSuffix='" + fileSuffix + "'");

            // One temp root for the whole job so cleanup is a single DestroyImmediate, and nothing this tool
            // creates can be mistaken for scene content or saved into the (already dirty) open scene.
            var tempRoot = new GameObject("~UmaRaceBodyExport");
            tempRoot.hideFlags = HideFlags.DontSave;

            try
            {
                var generator = EnsureGenerator(tempRoot, report);
                if (generator == null)
                    return EditorJobResult.Failure("No UMA generator could be resolved or created.", report.ToString());

                var failures = 0;
                foreach (var race in races)
                {
                    if (!ExportRace(race, tempRoot, generator, outDir, report, fixSkeletonRoot, fileSuffix))
                        failures++;
                }

                WriteReport(outDir, report);
                return failures == 0
                    ? EditorJobResult.Success(report.ToString())
                    : EditorJobResult.Failure(failures + " of " + races.Length + " race(s) failed.", report.ToString());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempRoot);
            }
        }

        /// <summary>
        ///     Prefab holding a FULLY WIRED UMA generator: global context, mesh combiner and texture merge.
        ///     See <see cref="EnsureGenerator" /> for why handing one together with AddComponent does not work.
        /// </summary>
        public const string GeneratorPrefabPath = "Assets/02_Shared/Prefabs/Systems/UMA_GLIB_Runtime.prefab";

        /// <summary>
        ///     Reuses a generator already in the scene if there is one, otherwise instantiates the wired
        ///     prefab under the temp root. Reuse is preferred: the scene's context is the one the project's
        ///     own avatars resolve against.
        /// </summary>
        private static UMAGeneratorBuiltin EnsureGenerator(GameObject tempRoot, StringBuilder report)
        {
            var existing = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include);
            if (existing is UMAGeneratorBuiltin reused)
            {
                report.AppendLine("generator=reused name=" + reused.name +
                                  " scene=" + reused.gameObject.scene.name);
                return reused;
            }

            // NO generator in the open scene. Do NOT hand-build one with AddComponent: UMA's generator
            // carries serialized dependencies - textureMerge is a ScriptableObject, alongside the mesh
            // combiner and the context - that an AddComponent'd instance leaves null. UMAGeneratorBuiltin
            // only LOGS the missing textureMerge and carries on, so generation runs all the way into
            // TextureProcessPRO and dies on a NullReferenceException naming neither the generator nor the
            // field. Measured: exporting from the InventoryIconRender scene failed on BOTH races that way.
            // Instantiate the wired prefab instead - the same object the project's scenes use.
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GeneratorPrefabPath);
            if (prefab == null)
            {
                report.AppendLine("FAILED no UMA generator in the open scene, and the wired prefab is missing: " +
                                  GeneratorPrefabPath);
                return null;
            }

            var instance = UnityEngine.Object.Instantiate(prefab, tempRoot.transform, false);
            instance.name = "UMA_GLIB (export)";
            instance.hideFlags = HideFlags.DontSave;

            var created = instance.GetComponentInChildren<UMAGeneratorBuiltin>(true);
            report.AppendLine("generator=instantiated " + GeneratorPrefabPath + " name=" +
                              (created != null ? created.name : "(NO GENERATOR IN PREFAB)"));
            return created;
        }

        private static bool ExportRace(
            string race,
            GameObject tempRoot,
            UMAGeneratorBuiltin generator,
            string outDir,
            StringBuilder report,
            bool fixSkeletonRoot,
            string fileSuffix)
        {
            report.AppendLine();
            report.AppendLine("--- race=" + race + " ---");

            var raceData = UMAAssetIndexer.Instance != null ? UMAAssetIndexer.Instance.HasRace(race) : null;
            if (raceData == null)
            {
                report.AppendLine("FAILED race not found in UMAAssetIndexer: " + race);
                return false;
            }

            report.AppendLine("raceAsset=" + AssetDatabase.GetAssetPath(raceData));

            var go = new GameObject("Uma_" + race);
            go.transform.SetParent(tempRoot.transform, false);
            go.AddComponent<Animator>();
            var avatar = go.AddComponent<DynamicCharacterAvatar>();

            // See the file header - without this the mesh is freed and the export is empty.
            avatar.markNotReadable = false;
            // Keep the generated avatar alive; UMA otherwise tears it down after generation.
            avatar.keepAvatar = true;
            // The project's own editor guard: UMA's animator recreation can destroy Animators in editor contexts.
            avatar.RecreateAnimatorOnRaceChange = false;

            try
            {
                UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
                UmaAnimationControllerUtility.EnsureAnimationController(avatar);

                avatar.ChangeRace(race);
                avatar.BuildCharacter();

                var umaData = avatar.umaData;
                if (umaData == null)
                {
                    report.AppendLine("FAILED avatar produced no UMAData.");
                    return false;
                }

                if (!TryGenerate(avatar, generator, umaData, report))
                    return false;

                var renderers = umaData.GetRenderers();
                if (renderers == null || renderers.Length == 0)
                {
                    report.AppendLine("FAILED generation produced no SkinnedMeshRenderers.");
                    return false;
                }

                if (fixSkeletonRoot)
                {
                    for (var i = 0; i < renderers.Length; i++)
                    {
                        // Captured BEFORE the append, so the reset can tell which bones arrived with a real
                        // bindpose and which were synthesised to close the hierarchy.
                        var originalBoneCount = renderers[i].bones != null ? renderers[i].bones.Length : 0;

                        EnsureSingleSkeletonRoot(go, renderers[i], report);
                        ResetSkeletonToBindPose(renderers[i], originalBoneCount, report);

                        // Self-check: after the reset the mesh and skeleton must agree.
                        DescribeBindPose(renderers[i], report);
                    }
                }
                else
                {
                    report.AppendLine("  skeletonRoot=SKIPPED (A/B: fix disabled)");
                }

                DescribeRenderers(renderers, report);

                for (var i = 0; i < renderers.Length; i++)
                    DescribeBindPose(renderers[i], report);

                SaveAtlasTextures(renderers, outDir, race, report);

                var fbxPath = Path.Combine(outDir, race + fileSuffix + ".fbx");
                var exported = ExportFbx(fbxPath, go);
                report.AppendLine("fbx=" + (exported ?? "(null)"));

                if (string.IsNullOrEmpty(exported) || !File.Exists(exported))
                {
                    report.AppendLine("FAILED FBX Exporter returned no file.");
                    return false;
                }

                report.AppendLine("fbxBytes=" + new FileInfo(exported).Length.ToString(CultureInfo.InvariantCulture));
                return true;
            }
            catch (Exception exception)
            {
                // The STACK, not just the message. These failures come from inside UMA's generator, and
                // "Object reference not set to an instance of an object" names neither the call nor the owner.
                report.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                report.AppendLine(exception.StackTrace ?? "(no stack)");
                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        ///     Drives generation to completion synchronously. BuildCharacter only marks the UMAData dirty;
        ///     the generator normally picks it up on a later frame, which does not happen in edit mode.
        /// </summary>
        private static bool TryGenerate(
            DynamicCharacterAvatar avatar,
            UMAGeneratorBuiltin generator,
            UMAData umaData,
            StringBuilder report)
        {
            generator.GenerateSingleUMA(umaData, true);

            // GenerateSingleUMA returns true even when it bails at its own UMAData.Validate() check
            // (UMAGeneratorBuiltin.cs:270) having built nothing, so these flags are the only in-band
            // signal that the requested build did not run. Refuse the race here: everything below this
            // point (bindpose reset, renderer description, FBX write) would report a half-built avatar
            // as a success.
            if (umaData.isMeshDirty || umaData.isTextureDirty || umaData.isShapeDirty)
            {
                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "FAILED generation did not complete, still dirty: {0}",
                    DirtyFlags(umaData)));
                return false;
            }

            return true;
        }

        /// <summary>Names only the flags that survived generation, for the failure line.</summary>
        private static string DirtyFlags(UMAData umaData)
        {
            var flags = new List<string>(3);
            if (umaData.isMeshDirty)
                flags.Add("mesh");
            if (umaData.isTextureDirty)
                flags.Add("texture");
            if (umaData.isShapeDirty)
                flags.Add("shape");
            return string.Join(",", flags);
        }

        private static void DescribeRenderers(SkinnedMeshRenderer[] renderers, StringBuilder report)        {
            report.AppendLine("renderers=" + renderers.Length.ToString(CultureInfo.InvariantCulture));

            for (var i = 0; i < renderers.Length; i++)
            {
                var smr = renderers[i];
                var mesh = smr != null ? smr.sharedMesh : null;
                if (mesh == null)
                {
                    report.AppendLine("  [" + i + "] null mesh");
                    continue;
                }

                // Every one of these reads throws on an unreadable mesh, so report readability first.
                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "  [{0}] name={1} readable={2} verts={3} subMeshes={4} bones={5} bindposes={6} vertsWithWeights={7}",
                    i,
                    smr.name,
                    mesh.isReadable,
                    mesh.vertexCount,
                    mesh.subMeshCount,
                    smr.bones != null ? smr.bones.Length : 0,
                    mesh.bindposes != null ? mesh.bindposes.Length : 0,
                    CountWeightedVertices(mesh)));
            }
        }

        /// <summary>
        ///     Compares each stored bindpose against the bone's transform RIGHT NOW.
        ///     <para>
        ///     This is the measurement that explains a distorted rig. A skinned mesh is only correct when the stored
        ///     bindposes correspond to the skeleton's current configuration; if the skeleton has been POSED away
        ///     from its bind (which is exactly how UMA applies DNA - by rotating bones), then the mesh and the
        ///     skeleton disagree, and every exporter that captures "skeleton as-is, mesh in bind" writes an FBX
        ///     that deforms wrongly on import. Counting bones and weights cannot see this; the delta can.
        ///     </para>
        /// </summary>
        private static void DescribeBindPose(SkinnedMeshRenderer smr, StringBuilder report)
        {
            if (smr == null)
                return;

            var mesh = smr.sharedMesh;
            var bones = smr.bones;
            if (mesh == null || bones == null || !mesh.isReadable)
                return;

            var poses = mesh.bindposes;
            if (poses == null || poses.Length != bones.Length)
                return;

            var transform = smr.transform;
            report.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  smr localPos={0} localEuler={1} lossyScale={2} rootBone={3}",
                transform.localPosition.ToString("F4"),
                transform.localRotation.eulerAngles.ToString("F2"),
                transform.lossyScale.ToString("F4"),
                smr.rootBone != null ? smr.rootBone.name : "(null)"));

            var localToWorld = transform.localToWorldMatrix;
            var mismatched = 0;
            var worstDelta = 0f;
            var worstBone = "(none)";

            for (var i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null)
                    continue;

                // What the bindpose WOULD be if the skeleton were sitting in its bind configuration.
                var expected = bones[i].worldToLocalMatrix * localToWorld;
                var delta = MaxElementDelta(expected, poses[i]);
                if (delta > 0.001f)
                    mismatched++;
                if (delta > worstDelta)
                {
                    worstDelta = delta;
                    worstBone = bones[i].name;
                }
            }

            report.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  bindpose-vs-current: mismatched={0}/{1} worstDelta={2:F4} worstBone='{3}'",
                mismatched,
                bones.Length,
                worstDelta,
                worstBone));
        }

        /// <summary>
        ///     Puts the skeleton back into its BIND pose before export, and recomputes every bindpose to match.
        ///     <para>
        ///     WHY THIS IS REQUIRED: measured on the generated male body, 111 of 167 bones had a bindpose that
        ///     disagreed with the bone's actual transform (worst delta 2.81). UMA applies DNA by ROTATING BONES,
        ///     so a generated avatar is deliberately posed away from its bind, while the mesh keeps its T-pose
        ///     bindposes. Unity renders that correctly, but an FBX that carries "skeleton as currently posed" plus
        ///     "mesh with T-pose bindposes" is self-inconsistent: Blender treats the incoming pose as the REST
        ///     pose, the stored bindposes then describe a different configuration, and the mesh imports distorted
        ///     (observed: spiked head, collapsed arm). Restoring the bind pose makes the two agree.
        ///     </para>
        ///     <para>
        ///     It is also the right reference for authoring: a garment wants the canonical T-pose body.
        ///     Bones appended by <see cref="EnsureSingleSkeletonRoot"/> have no stored bindpose; they are
        ///     anchored to a child that does and inherit the POSE offset between them - see the pass-2
        ///     comment in the body. Combining their pose-local with a bind-space parent instead put all 56
        ///     of them in a frame that was neither, measured at up to 2.6 m from their own children.
        ///     </para>
        /// </summary>
        private static void ResetSkeletonToBindPose(
            SkinnedMeshRenderer smr,
            int originalBoneCount,
            StringBuilder report)
        {
            var mesh = smr.sharedMesh;
            var bones = smr.bones;
            if (mesh == null || bones == null || !mesh.isReadable)
                return;

            var poses = mesh.bindposes;
            if (poses == null || poses.Length != bones.Length)
            {
                report.AppendLine("  bindPoseReset=SKIPPED (bones/bindposes mismatch)");
                return;
            }

            var stopAt = smr.transform;
            var localToWorld = stopAt.localToWorldMatrix;

            var storedIndex = new Dictionary<Transform, int>();
            for (var i = 0; i < originalBoneCount && i < bones.Length; i++)
            {
                if (bones[i] != null)
                    storedIndex[bones[i]] = i;
            }

            // Distinct bones, parents first, so a parent's bind world matrix is known before its children.
            var ordered = new List<Transform>(bones.Length);
            var seen = new HashSet<Transform>();
            for (var i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && seen.Add(bones[i]))
                    ordered.Add(bones[i]);
            }

            ordered.Sort((a, b) => AncestorDepth(a, stopAt).CompareTo(AncestorDepth(b, stopAt)));

            var desired = new Dictionary<Transform, Matrix4x4>(ordered.Count);
            var restored = 0;
            var inherited = 0;

            // ---- Pass 1: bones the mesh HAS a bindpose for. Order-independent - the formula reads only
            // the stored matrix, never a parent, so these land in the bind frame whatever runs first.
            for (var i = 0; i < ordered.Count; i++)
            {
                var bone = ordered[i];
                if (!storedIndex.TryGetValue(bone, out var index))
                    continue;

                // bindpose = bone.worldToLocalMatrix * smr.localToWorldMatrix, so invert it.
                desired[bone] = localToWorld * poses[index].inverse;
                restored++;
            }

            // ---- Pass 2: the appended ancestors. They have NO stored bindpose, and their POSE-local
            // transform is not a usable substitute here: combining it with a BIND-space parent yields a
            // position in neither space. Measured on the male, that put all 56 of them up to 2.6 m from
            // their OWN children, so Blender drew a second, upright skeleton through a lying body.
            //
            // Instead, anchor each one to a CHILD that is already placed and carry the POSE offset
            // between them across:
            //     world = bindWorld(child) * (poseWorld(child)^-1 * poseWorld(bone))
            // i.e. keep the bone exactly where it sits relative to its child, expressed in the child's
            // bind frame. Deepest first, so a run of appended bones resolves from the leaves upward.
            var pending = new List<Transform>();
            for (var i = 0; i < ordered.Count; i++)
            {
                if (!desired.ContainsKey(ordered[i]))
                    pending.Add(ordered[i]);
            }

            pending.Sort((a, b) => AncestorDepth(b, stopAt).CompareTo(AncestorDepth(a, stopAt)));

            for (var i = 0; i < pending.Count; i++)
            {
                var bone = pending[i];
                var anchor = FindPlacedChild(bone, desired);

                if (anchor == null)
                {
                    // No placed child. Not expected - every appended bone was added FOR a child - but
                    // fall back to the old parent relationship rather than dropping the bone entirely.
                    desired[bone] = ParentWorld(bone, desired) * LocalMatrix(bone);
                    inherited++;
                    continue;
                }

                var poseRelative = anchor.worldToLocalMatrix * bone.localToWorldMatrix;
                desired[bone] = desired[anchor] * poseRelative;
                inherited++;
            }

            // ---- Pass 3: write the locals. `ordered` is parents-first, so ParentWorld always resolves.
            // Nothing above has touched a live transform, so every read was still the pose.
            for (var i = 0; i < ordered.Count; i++)
            {
                var bone = ordered[i];
                ApplyLocal(bone, ParentWorld(bone, desired).inverse * desired[bone]);
            }

            // Recompute every bindpose from the pose we just wrote, so the FBX is internally consistent.
            var rebuilt = new Matrix4x4[bones.Length];
            for (var i = 0; i < bones.Length; i++)
                rebuilt[i] = bones[i] != null ? desired[bones[i]].inverse * localToWorld : poses[i];
            mesh.bindposes = rebuilt;

            report.AppendLine("  bindPoseReset=restored " + restored + " bone(s), inherited " + inherited);
        }

        private static Matrix4x4 ParentWorld(Transform bone, Dictionary<Transform, Matrix4x4> desired)
        {
            var parent = bone.parent;
            if (parent == null)
                return Matrix4x4.identity;

            return desired.TryGetValue(parent, out var world) ? world : parent.localToWorldMatrix;
        }

        /// <summary>
        ///     First child of <paramref name="bone" /> that already has a position in the bind frame - the
        ///     anchor an appended ancestor is placed against. Non-bone children (UMA parents the renderer
        ///     under the avatar root) are skipped by the dictionary lookup, not by type.
        /// </summary>
        private static Transform FindPlacedChild(Transform bone, Dictionary<Transform, Matrix4x4> desired)
        {
            for (var i = 0; i < bone.childCount; i++)
            {
                var child = bone.GetChild(i);
                if (desired.ContainsKey(child))
                    return child;
            }

            return null;
        }

        private static int AncestorDepth(Transform bone, Transform stopAt)
        {
            var depth = 0;
            var current = bone;
            while (current != null && current != stopAt)
            {
                depth++;
                current = current.parent;
            }

            return depth;
        }

        private static Matrix4x4 LocalMatrix(Transform bone) =>
            Matrix4x4.TRS(bone.localPosition, bone.localRotation, bone.localScale);

        private static void ApplyLocal(Transform bone, Matrix4x4 local)
        {
            bone.localPosition = local.GetColumn(3);
            bone.localRotation = local.rotation;
            bone.localScale = new Vector3(
                local.GetColumn(0).magnitude,
                local.GetColumn(1).magnitude,
                local.GetColumn(2).magnitude);
        }

        private static float MaxElementDelta(Matrix4x4 a, Matrix4x4 b)        {
            var worst = 0f;
            for (var c = 0; c < 4; c++)
            {
                for (var r = 0; r < 4; r++)
                {
                    var d = Mathf.Abs(a[r, c] - b[r, c]);
                    if (d > worst)
                        worst = d;
                }
            }

            return worst;
        }

        /// <summary>Counts vertices carrying at least one non-zero bone weight - the check that the rig survived.</summary>
        private static int CountWeightedVertices(Mesh mesh)
        {
            if (mesh == null || !mesh.isReadable)
                return -1;

            var weights = mesh.boneWeights;
            if (weights == null)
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

        /// <summary>
        ///     Connects the deform-bone set to a single root so Blender receives ONE armature.
        ///     <para>
        ///     UMA's <c>SkinnedMeshRenderer.bones</c> holds only the DEFORMING bones, so the non-deforming spine
        ///     of the hierarchy - <c>Global</c> and <c>Hips</c> - is absent. Unity's FBX Exporter promotes every
        ///     bone whose parent it cannot see to an armature root, so a raw export arrives in Blender as THREE
        ///     armatures (<c>LowerBack</c> / <c>LeftUpLeg</c> / <c>RightUpLeg</c>) and three ARMATURE modifiers
        ///     on one mesh. Measured by importing the first export into Blender 5.1.
        ///     </para>
        ///     <para>
        ///     Missing ancestors are APPENDED, never inserted. <c>BoneWeight.boneIndex0..3</c> index into
        ///     <c>bones</c>, so inserting anywhere but the end would silently corrupt every weight in the mesh.
        ///     The appended bones carry no weight, so their bindposes cannot change the result - they exist only
        ///     to close the chain.
        ///     </para>
        /// </summary>
        private static void EnsureSingleSkeletonRoot(
            GameObject avatarRoot,
            SkinnedMeshRenderer smr,
            StringBuilder report)
        {
            if (smr == null)
                return;

            var mesh = smr.sharedMesh;
            var sourceBones = smr.bones;
            if (mesh == null || sourceBones == null || sourceBones.Length == 0)
                return;

            if (!mesh.isReadable)
            {
                report.AppendLine("  skeletonRoot=SKIPPED (mesh not readable)");
                return;
            }

            var bindposes = mesh.bindposes;
            if (bindposes == null || bindposes.Length != sourceBones.Length)
            {
                report.AppendLine("  skeletonRoot=SKIPPED (bones/bindposes length mismatch)");
                return;
            }

            var bones = new List<Transform>(sourceBones);
            var poses = new List<Matrix4x4>(bindposes);
            var known = new HashSet<Transform>(sourceBones);
            var stopAt = avatarRoot.transform;
            var localToWorld = smr.transform.localToWorldMatrix;
            var appended = 0;

            for (var i = 0; i < sourceBones.Length; i++)
            {
                var parent = sourceBones[i] != null ? sourceBones[i].parent : null;
                while (parent != null)
                {
                    if (known.Add(parent))
                    {
                        bones.Add(parent);
                        poses.Add(parent.worldToLocalMatrix * localToWorld);
                        appended++;
                    }

                    if (parent == stopAt)
                        break;

                    parent = parent.parent;
                }
            }

            if (appended == 0)
            {
                report.AppendLine("  skeletonRoot=already single-rooted");
                return;
            }

            // bindposes first: SkinnedMeshRenderer.bones validates its length against the mesh's bindposes,
            // so writing bones first would trip that check.
            mesh.bindposes = poses.ToArray();
            smr.bones = bones.ToArray();

            Transform root = null;
            for (var i = 0; i < bones.Count; i++)
            {
                if (bones[i] != null && bones[i].parent == stopAt)
                {
                    root = bones[i];
                    break;
                }
            }

            if (root != null)
                smr.rootBone = root;

            report.AppendLine("  skeletonRoot=appended " + appended + " ancestor bone(s); rootBone=" +
                              (root != null ? root.name : "(unchanged)"));
        }

        private static string ExportFbx(string fbxPath, GameObject root)
        {
            var options = new ExportModelOptions
            {
                // Model only - the avatar has no animation worth exporting and anim export can fail the call.
                ModelAnimIncludeOption = Include.Model,
                // Single root: keep the character's own local space so the rig lands at the origin in Blender.
                ObjectPosition = ObjectPosition.LocalCentered,
                ExportFormat = ExportFormat.Binary
            };

            return ModelExporter.ExportObject(fbxPath, root, options);
        }

        /// <summary>
        ///     Writes the generated body atlas next to the FBX. UMA builds the body texture at generation
        ///     time, so it exists only in memory and would otherwise be lost on the way to Blender.
        /// </summary>
        private static void SaveAtlasTextures(
            SkinnedMeshRenderer[] renderers,
            string outDir,
            string race,
            StringBuilder report)
        {
            var seen = new HashSet<int>();
            var saved = 0;

            for (var r = 0; r < renderers.Length; r++)
            {
                var materials = renderers[r] != null ? renderers[r].sharedMaterials : null;
                if (materials == null)
                    continue;

                for (var m = 0; m < materials.Length; m++)
                {
                    var texture = ResolveMainTexture(materials[m]);
                    if (texture == null || !seen.Add(texture.GetInstanceID()))
                        continue;

                    var fileName = race + "_atlas_" + saved + ".png";
                    var path = Path.Combine(outDir, fileName);
                    if (TryWritePng(texture, path))
                    {
                        report.AppendLine("texture=" + fileName + " " + texture.width + "x" + texture.height);
                        saved++;
                    }
                    else
                    {
                        report.AppendLine("texture=UNREADABLE " + texture.GetType().Name + " (" + texture.name + ")");
                    }
                }
            }

            if (saved == 0)
                report.AppendLine("texture=(none saved)");
        }

        private static Texture ResolveMainTexture(Material material)
        {
            if (material == null)
                return null;

            if (material.HasProperty("_BaseMap"))
            {
                var baseMap = material.GetTexture("_BaseMap");
                if (baseMap != null) return baseMap;
            }

            if (material.HasProperty("_MainTex"))
            {
                var mainTex = material.GetTexture("_MainTex");
                if (mainTex != null) return mainTex;
            }

            return material.mainTexture;
        }

        private static bool TryWritePng(Texture texture, string path)
        {
            var asTexture2D = texture as Texture2D;
            if (asTexture2D != null)
            {
                if (!asTexture2D.isReadable)
                    return false;

                File.WriteAllBytes(path, asTexture2D.EncodeToPNG());
                return true;
            }

            var asRenderTexture = texture as RenderTexture;
            if (asRenderTexture == null)
                return false;

            // UMA commonly leaves the atlas as a RenderTexture; ReadPixels is the only way back to CPU.
            var previous = RenderTexture.active;
            Texture2D readable = null;
            try
            {
                RenderTexture.active = asRenderTexture;
                readable = new Texture2D(asRenderTexture.width, asRenderTexture.height, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0f, 0f, asRenderTexture.width, asRenderTexture.height), 0, 0);
                readable.Apply();
                File.WriteAllBytes(path, readable.EncodeToPNG());
                return true;
            }
            finally
            {
                RenderTexture.active = previous;
                if (readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }

        private static void WriteReport(string outDir, StringBuilder report)
        {
            try
            {
                File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaRaceBodyExporter] could not write report: " + exception.Message);
            }
        }

        // ------------------------------------------------------------------ menu

        [MenuItem("Zombera/Content/Export Base Body (male + female) to FBX", priority = 1100)]
        private static void MenuExportPlayableRaces()
        {
            if (Queue(null, out var error))
                return;

            Debug.LogWarning("[UmaRaceBodyExporter] export refused: " + error);
        }
    }
}
#endif
