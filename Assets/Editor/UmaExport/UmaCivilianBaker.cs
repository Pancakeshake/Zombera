#if UNITY_EDITOR
// UmaCivilianBaker.cs
// Bakes a randomised UMA civilian into a PLAIN, non-UMA prefab: mesh, materials, atlas textures and the
// Humanoid avatar all become real assets, and the result carries no DynamicCharacterAvatar / UMAData.
//
// WHY THIS EXISTS. Every spawned unit currently builds its own UMA character at runtime -
// PlayerSpawner -> SpawnAppearanceStylingService -> AppearanceProfileService.BuildCharacter(). Measured
// at ~150 ms per character (the 'Players' stage is 2.8-3.5 s in a build for a 20-member squad), and it
// gives every instance its OWN generated 2048x2048 atlas RenderTexture. A crowd that never changes
// appearance pays all of that for nothing.
//
// A baked prefab instantiates an ordinary SkinnedMeshRenderer + Animator. No Validate, no
// MeshPreprocess, no TextureProcessPRO, no MeshCombiner, no skeleton build. The atlas becomes a shared
// project asset instead of a per-instance RenderTexture.
//
// WHAT IS LOST, and why this is the CROWD tier only: DNA morphs, runtime wardrobe swaps and
// per-character randomisation. EquipmentSystem.AppearanceUma and AppearanceProfileService both resolve
// a DynamicCharacterAvatar and will report an error on a baked prefab - a baked civilian must not be
// routed through the profile-apply path.
//
// THIS RUNS AS AN EDITORJOB, NOT INSIDE A TOOL CALL. Measured: the synchronous version exceeded the
// pipeline server's 30 s main-thread limit. PNG-encoding three 2048x2048 channels and reimporting them
// with CompressedHQ is most of that. EditorJobQueue runs on EditorApplication.update with no tool call
// in flight, so the limit does not apply (AGENTS.md section 9).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Editor
{
    /// <summary>
    ///     Queues an editor job that bakes one randomised UMA civilian to a non-UMA prefab.
    /// </summary>
    public static partial class UmaCivilianBaker
    {
        public const string OutputRelativeDir = "artifacts/uma-civilian";

        /// <summary>Prefab/mesh/material/texture assets land here (inside Assets/, so Unity imports them).</summary>
        public const string TargetFolder = "Assets/00_Inbox/Characters/UmaCivilians";

        /// <summary>
        ///     Prefab holding a FULLY WIRED UMA generator. Do NOT hand-build one with AddComponent: the
        ///     generator carries serialized dependencies (textureMerge, combiner, context) that
        ///     AddComponent leaves null, and UMA only LOGS the missing one before dying later on an
        ///     exception naming neither the generator nor the field.
        /// </summary>
        private const string GeneratorPrefabPath = "Assets/02_Shared/Prefabs/Systems/UMA_GLIB_Runtime.prefab";

        /// <summary>Default seed. Fixed so a bake is reproducible; change it for a different civilian.</summary>
        public const int DefaultSeed = 20260119;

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
        ///     Queues the bake and returns immediately. A non-positive <paramref name="seed" /> uses
        ///     <see cref="DefaultSeed" />.
        /// </summary>
        public static bool Queue(int seed, out string error)
        {
            var resolved = seed > 0 ? seed : DefaultSeed;
            return EditorJobQueue.TryBegin(
                "uma-civilian-bake",
                () => Bake(resolved),
                out error);
        }

        public static bool Queue(out string error) => Queue(DefaultSeed, out error);

        /// <summary>
        ///     Parameterless entry point for the CLI and MCP <c>reflection-method-call</c>. An
        ///     <c>out</c> parameter cannot be serialized by the reflector, so the queueing surface is
        ///     exposed as a plain string-returning call - which also keeps the request trivial.
        /// </summary>
        public static string QueueBake()
        {
            return Queue(DefaultSeed, out var error) ? "queued" : "refused: " + error;
        }

        private static EditorJobResult Bake(int seed)
        {
            var report = new StringBuilder();
            report.AppendLine("UMA CIVILIAN BAKE");
            report.AppendLine("unity=" + Application.unityVersion);
            report.AppendLine("seed=" + seed.ToString(CultureInfo.InvariantCulture));
            report.AppendLine("target=" + TargetFolder);

            EnsureFolders();

            // One temp root for the whole job so cleanup is a single DestroyImmediate, and nothing here
            // can be mistaken for scene content or saved into the (possibly dirty) open scene.
            var tempRoot = new GameObject("~UmaCivilianBake");
            tempRoot.hideFlags = HideFlags.DontSave;

            GameObject go = null;
            try
            {
                var generator = EnsureGenerator(tempRoot, report);
                if (generator == null)
                    return EditorJobResult.Failure("No UMA generator could be resolved.", report.ToString());

                go = BuildRandomAvatar(tempRoot, generator, seed, report);
                if (go == null)
                    return EditorJobResult.Failure("The avatar build produced no usable character.", report.ToString());

                var animator = go.GetComponent<Animator>();
                var renderers = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                report.AppendLine("renderers=" + renderers.Length.ToString(CultureInfo.InvariantCulture));
                if (renderers.Length == 0)
                    return EditorJobResult.Failure("No SkinnedMeshRenderer on the built avatar.", report.ToString());

                // Strip UMA before baking: the objects are ours from here, and a leftover UMAData would
                // tear the generated meshes down while they are being saved.
                //
                // Stripping DESTROYS the UMAData, and its OnDestroy calls CleanMesh(true) (UMAData.cs:2441),
                // which destroys every renderer AND its sharedMesh (UMAData.cs:2562-2563) - exactly the
                // objects the loop below copies. staticCharacter is UMA's own "do not tear this down"
                // switch: OnDestroy returns immediately while it is set (UMAData.cs:2426), which is what
                // StandAloneDNA sets for the same reason. Without it the strip takes the renderers, their
                // meshes, the generated materials and the atlas RenderTextures with it.
                var umaData = go.GetComponentInChildren<UMAData>(true);
                if (umaData != null)
                    umaData.staticCharacter = true;

                StripUmaComponents(go, report);

                var failures = 0;
                for (var i = 0; i < renderers.Length; i++)
                    if (!BakeRenderer(renderers[i], i, seed, report))
                        failures++;

                BakeAvatar(animator, seed, report);

                // A prefab cannot keep a scene parent, and HideFlags.DontSave would exclude it.
                go.transform.SetParent(null, true);
                ClearHideFlagsRecursive(go);
                go.name = "Civilian_Baked_" + seed.ToString(CultureInfo.InvariantCulture);

                var prefabPath = TargetFolder + "/" + go.name + ".prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, prefabPath, out var prefabOk);
                report.AppendLine();
                report.AppendLine("prefab=" + prefabPath);
                report.AppendLine("prefabSaved=" + prefabOk + " prefabAsset=" + (prefab != null));

                if (prefab == null)
                    return EditorJobResult.Failure("SaveAsPrefabAsset produced no prefab.", report.ToString());

                DescribePrefab(prefab, report);
                WriteReport(report);

                return failures == 0
                    ? EditorJobResult.Success(report.ToString())
                    : EditorJobResult.Failure(failures + " renderer(s) failed to bake.", report.ToString());
            }
            catch (Exception exception)
            {
                // The STACK, not just the message: these failures come from inside UMA's generator and
                // "Object reference not set to an instance of an object" names neither call nor owner.
                report.AppendLine("EXCEPTION " + exception.GetType().Name + ": " + exception.Message);
                report.AppendLine(exception.StackTrace ?? "(no stack)");
                WriteReport(report);
                return EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message, report.ToString());
            }
            finally
            {
                if (go != null)
                    UnityEngine.Object.DestroyImmediate(go);

                UnityEngine.Object.DestroyImmediate(tempRoot);
                AssetDatabase.SaveAssets();
            }
        }

        private static GameObject BuildRandomAvatar(
            GameObject tempRoot, UMAGeneratorBuiltin generator, int seed, StringBuilder report)
        {
            // Seeded so the same civilian comes back every run: UnityEngine.Random drives
            // AppearanceProfileService.GenerateRandomProfile. Random is PROCESS-GLOBAL, so a bake must not leave
            // every later consumer in this editor session starting from a fixed, bake-specific sequence; the state
            // from before the seed goes back on the way out, including on the early return and on an exception.
            var randomState = UnityEngine.Random.state;
            UnityEngine.Random.InitState(seed);
            try
            {
                var go = new GameObject("Uma_Civilian");
                go.transform.SetParent(tempRoot.transform, false);
                go.AddComponent<Animator>();
                var avatar = go.AddComponent<DynamicCharacterAvatar>();

                // UMA frees the CPU-side mesh by default; every read after that throws and the bake would
                // write an empty asset. See UmaRaceBodyExporter's header.
                avatar.markNotReadable = false;
                // Keep the generated avatar alive; UMA otherwise tears it down after generation.
                avatar.keepAvatar = true;
                avatar.RecreateAnimatorOnRaceChange = false;

                avatar.Initialize();
                UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
                UmaAnimationControllerUtility.EnsureAnimationController(avatar);

                // The game's own randomise-and-apply: a null profile means GenerateRandomProfile("HumanMale").
                SpawnAppearanceStylingService.ApplySelectedAppearanceProfile(go, null, null);

                var umaData = avatar.umaData;
                report.AppendLine("race=" + (avatar.activeRace != null ? avatar.activeRace.name : "(null)"));
                if (umaData == null)
                {
                    report.AppendLine("FAILED: apply produced no UMAData");
                    return null;
                }

                // BuildCharacter only flags the UMAData dirty; the generator would pick it up on a later
                // frame, which never comes in edit mode. Drive it synchronously.
                generator.GenerateSingleUMA(umaData, true);

                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "stillDirty mesh={0} texture={1} shape={2}",
                    umaData.isMeshDirty, umaData.isTextureDirty, umaData.isShapeDirty));

                // WHAT THE SEED ACTUALLY PICKED. Without this the submesh count is the only clue that the
                // randomiser chose no hair, and "the character is bald" looks like a bake defect rather
                // than a wardrobe draw. GenerateRandomProfile only randomises height + colours + hair/beard.
                var wardrobe = avatar.WardrobeRecipes;
                report.AppendLine("wardrobeEntries=" + (wardrobe != null ? wardrobe.Count : 0));
                if (wardrobe != null)
                {
                    foreach (var entry in wardrobe)
                        report.AppendLine("  wardrobe[" + entry.Key + "]=" +
                                          (entry.Value != null ? entry.Value.name : "(null)"));
                }

                var dna = avatar.GetDNA();
                if (dna != null && dna.TryGetValue("height", out var heightEntry))
                    report.AppendLine("dna.height=" + heightEntry.Value.ToString("F3", CultureInfo.InvariantCulture));

                return go;
            }
            finally
            {
                UnityEngine.Random.state = randomState;
            }
        }

        /// <summary>
        ///     Removes the UMA runtime components so the object is a plain skinned character. The skeleton
        ///     and the SkinnedMeshRenderer are deliberately left exactly where UMA put them - rebuilding
        ///     the hierarchy would mean re-creating 102 bones and hoping they land in the same place.
        /// </summary>
        private static void StripUmaComponents(GameObject go, StringBuilder report)
        {
            // Matched by exact type NAME, not by generic type argument: UMAExpressionPlayer lives in
            // UMA.PoseTools and UMASimpleLOD in UMA.Examples, so a wrong using is a compile error for a
            // component that may not even be present.
            var strip = new HashSet<string>
            {
                "DynamicCharacterAvatar", "UMAData", "UMAAvatarBase",
                "UMAExpressionPlayer", "UMASimpleLOD", "StandAloneDNA"
            };

            var removed = new List<string>();
            foreach (var component in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null) continue;
                var typeName = component.GetType().Name;
                if (!strip.Contains(typeName)) continue;

                removed.Add(typeName);
                UnityEngine.Object.DestroyImmediate(component);
            }

            report.AppendLine("stripped=" + (removed.Count > 0 ? string.Join(",", removed) : "(none)"));
        }

        private static UMAGeneratorBuiltin EnsureGenerator(GameObject tempRoot, StringBuilder report)
        {
            var existing = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include);
            if (existing is UMAGeneratorBuiltin reused)
            {
                report.AppendLine("generator=reused name=" + reused.name);
                return reused;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GeneratorPrefabPath);
            if (prefab == null)
            {
                report.AppendLine("FAILED: no generator in the open scene, and the wired prefab is missing: " +
                                  GeneratorPrefabPath);
                return null;
            }

            var instance = UnityEngine.Object.Instantiate(prefab, tempRoot.transform, false);
            instance.name = "UMA_GLIB (bake)";
            instance.hideFlags = HideFlags.DontSave;
            report.AppendLine("generator=instantiated " + GeneratorPrefabPath);
            return instance.GetComponentInChildren<UMAGeneratorBuiltin>(true);
        }

        private static void DescribePrefab(GameObject prefab, StringBuilder report)
        {
            var smr = prefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var animator = prefab.GetComponentInChildren<Animator>(true);

            report.AppendLine();
            report.AppendLine("--- baked prefab ---");
            report.AppendLine("renderer=" + (smr != null) + " animator=" + (animator != null));

            if (smr != null && smr.sharedMesh != null)
            {
                var mesh = smr.sharedMesh;
                var triangles = 0;
                for (var s = 0; s < mesh.subMeshCount; s++)
                    triangles += (int)(mesh.GetIndexCount(s) / 3);

                report.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "verts={0} tris={1} subMeshes={2} materials={3} bones={4} rootBone={5}",
                    mesh.vertexCount, triangles, mesh.subMeshCount, smr.sharedMaterials.Length,
                    smr.bones != null ? smr.bones.Length : 0,
                    smr.rootBone != null ? smr.rootBone.name : "(null)"));
            }

            if (animator != null)
            {
                var avatar = animator.avatar;
                report.AppendLine("avatar=" + (avatar != null) +
                                  " isHuman=" + (avatar != null && avatar.isHuman) +
                                  " isValid=" + (avatar != null && avatar.isValid));
            }

            // The whole point is that these are gone. A survivor here means the prefab still drags the
            // UMA runtime into every instantiation.
            var behaviours = prefab.GetComponentsInChildren<MonoBehaviour>(true);
            var umaLeft = 0;
            for (var i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] == null) continue;
                if (behaviours[i].GetType().Name.Contains("UMA")) umaLeft++;
            }

            report.AppendLine("umaComponentsRemaining=" + umaLeft);
        }

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/00_Inbox/Characters"))
                AssetDatabase.CreateFolder("Assets/00_Inbox", "Characters");

            if (!AssetDatabase.IsValidFolder(TargetFolder))
                AssetDatabase.CreateFolder("Assets/00_Inbox/Characters", "UmaCivilians");
        }

        private static Transform FindCommonRoot(Transform[] bones)
        {
            if (bones == null || bones.Length == 0) return null;

            var candidate = bones[0];
            if (candidate == null) return null;

            for (var i = 1; i < bones.Length; i++)
            {
                var bone = bones[i];
                var guard = 0;
                while (bone != null && candidate != null && bone != candidate && !bone.IsChildOf(candidate))
                {
                    candidate = candidate.parent;
                    if (++guard > 512) return null;
                }
            }

            return candidate;
        }

        private static void ClearHideFlagsRecursive(GameObject go)
        {
            go.hideFlags = HideFlags.None;
            for (var i = 0; i < go.transform.childCount; i++)
                ClearHideFlagsRecursive(go.transform.GetChild(i).gameObject);
        }

        private static void WriteReport(StringBuilder report)
        {
            try
            {
                Directory.CreateDirectory(OutputDirectory);
                File.WriteAllText(Path.Combine(OutputDirectory, "bake.txt"), report.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not write report: " + exception.Message);
            }
        }

        // ------------------------------------------------------------------ menu

        [MenuItem("Zombera/Content/Bake Randomised UMA Civilian to Prefab", priority = 1101)]
        private static void MenuBakeCivilian()
        {
            if (Queue(DefaultSeed, out var error))
                return;

            Debug.LogWarning("[UmaCivilianBaker] bake refused: " + error);
        }
    }
}
#endif
