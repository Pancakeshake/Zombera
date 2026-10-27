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
            if (IsSetRunning)
            {
                error = "A civilian set is baking stepped on EditorApplication.update; retry once set.txt stops growing.";
                return false;
            }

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

        /// <summary>
        ///     Legacy single-seed entry point. Its behaviour, output folder and asset names are deliberately
        ///     unchanged: <c>Assets/Survivor.prefab</c> is built from the prefab this produces.
        /// </summary>
        private static EditorJobResult Bake(int seed)
        {
            var summary = BakeOne(CivilianBakeRequest.Legacy(seed));
            return summary.Ok
                ? EditorJobResult.Success(summary.Details)
                : EditorJobResult.Failure(summary.Error, summary.Details);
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

        /// <summary>Creates <paramref name="folder" /> and any missing ancestor under Assets/.</summary>
        private static void EnsureFolderPath(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;

            var parent = Path.GetDirectoryName(folder);
            if (string.IsNullOrEmpty(parent)) return;

            parent = parent.Replace('\\', '/');
            EnsureFolderPath(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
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
