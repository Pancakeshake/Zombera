#if UNITY_EDITOR
// UmaClipSampler.cs
//
// DECODES UNITY HUMANOID CLIPS ONTO A UMA SKELETON AND WRITES THEM AS JSON.
//
// WHY THIS EXISTS. The player animation library (Assets/02_Shared/Animations/Players) is stored as
// Humanoid MUSCLE curves - `attribute: MotionT.x` with an EMPTY binding path. Those curves are
// meaningless without an Avatar: they name muscles, not bones, and the mapping from muscle space to
// bone transforms only exists inside Unity. Blender cannot read them, and re-deriving muscle space by
// hand needs the avatar's T-pose and limb lengths.
//
// The project already proved that Unity's own Humanoid retarget drives a UMA rig correctly:
// artifacts/master-studio/uma-retarget-hand.txt measured 53/55 human slots, 30/30 finger slots, and
// every sampled UMA bone DRIVEN. So Unity does the decoding here; Blender only has to rebuild the
// resulting world transforms on the master rigs.
//
// WHAT IS WRITTEN. Per clip, the WORLD position + rotation of every bone that actually moves, plus a
// shared rest snapshot. World space (not local) is deliberate: the retarget in Blender applies the
// delta `pose * rest^-1`, which is immune to the two rigs' differing bone rolls - the same reasoning
// scripts/blender/anim_retarget_run.py records for its world-space constraints.
//
// BOUNDS. MaxClips / MaxFramesPerClip are enforced inside the loop, so an over-ambitious request
// aborts with a report instead of running long (EditorJobQueue contract).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor.Anim
{
    /// <summary>Queues sampling of Unity Humanoid clips onto a UMA avatar, written as JSON for Blender.</summary>
    public static class UmaClipSampler
    {
        public const string PrefabPath =
            "Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab";

        public const string ClipRoot = "Assets/02_Shared/Animations/Players";
        private const string OutRelativeDir = "artifacts/anim/uma-loop";

        private const int MaxClips = 32;
        private const int MaxFramesPerClip = 180;

        /// <summary>Position/angle change under which a bone is treated as held still for the whole clip.</summary>
        private const float MoveEpsilonMetres = 0.0005f;
        private const float MoveEpsilonDegrees = 0.05f;

        public static readonly string[] DefaultClips =
        {
            "Idle_Loop", "Walk_Loop", "Jog_Fwd_Loop", "Sprint_Loop", "Crouch_Idle_Loop",
            "Katana_Draw", "Punch_Jab", "Melee_Combo", "Hit_Chest", "Dodge_Left",
            "Turn90_L", "Death01",
        };

        private static string[] _pending = DefaultClips;

        public static string QueueDefault() => Queue(DefaultClips);

        public static string QueueSpike() => Queue(new[] { "Idle_Loop" });

        public static string Queue(string[] clips) =>
            Enqueue(clips == null || clips.Length == 0 ? DefaultClips : clips);

        public static string QueueClips(string csv) =>
            Queue(string.IsNullOrWhiteSpace(csv)
                ? DefaultClips
                : csv.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray());

        private static string Enqueue(string[] clips)
        {
            _pending = clips;
            if (!EditorJobQueue.TryBegin("sample uma clips", Run, out var error))
                return "REFUSED: " + error;
            return "queued " + clips.Length + " clip(s): " + string.Join(", ", clips);
        }

        private static string ProjectRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        // ------------------------------------------------------------------ job body

        private static EditorJobResult Run()
        {
            var wanted = _pending ?? DefaultClips;
            var root = ProjectRoot;
            var outDir = Path.Combine(root, OutRelativeDir);
            var sampleDir = Path.Combine(outDir, "samples");
            Directory.CreateDirectory(outDir);
            Directory.CreateDirectory(sampleDir);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
                return EditorJobResult.Failure("prefab not found: " + PrefabPath);

            var active = SceneManager.GetActiveScene();
            var scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var report = new StringBuilder();
            var written = new List<string>();

            try
            {
                SceneManager.SetActiveScene(scratch);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scratch);
                if (instance == null)
                    return EditorJobResult.Failure("prefab instantiated to null");

                var animator = instance.GetComponentInChildren<Animator>(true);
                if (animator == null)
                    return EditorJobResult.Failure("no Animator under the instantiated prefab");
                var avatar = animator.avatar;
                if (avatar == null || !avatar.isValid || !avatar.isHuman)
                    return EditorJobResult.Failure(
                        "animator has no VALID HUMANOID avatar (avatar=" +
                        (avatar == null ? "null" : avatar.name + " valid=" + avatar.isValid +
                                                        " human=" + avatar.isHuman) + ")");

                var bones = CollectBones(instance);
                var duplicates = bones.GroupBy(b => b.Name).Where(g => g.Count() > 1)
                    .Select(g => g.Key).ToArray();

                report.AppendLine("prefab   : " + PrefabPath);
                report.AppendLine("avatar   : " + avatar.name + "  isHuman=" + avatar.isHuman);
                report.AppendLine("bones    : " + bones.Count + "  duplicates=" +
                                  (duplicates.Length == 0 ? "none" : string.Join(",", duplicates)));
                report.AppendLine("clips    : " + string.Join(", ", wanted));

                // THE AVATAR'S T-POSE, NOT THE PREFAB'S STORED POSE. Measured on this prefab: its bones
                // are stored with the arms hanging (LeftHand y=1.035 against LeftArm y=1.584 - 55 cm
                // below the shoulder), i.e. it was baked from a posed stance, and using those transforms
                // as the rest reference made every delta relative to a pose (the Blender solve then
                // produced a 1.64 m / 22 m basis translation). `humanDescription.skeleton` reports the
                // T-pose the avatar itself retargets against - 158 local transforms, composed here into
                // world space so every bone shares one frame with the sampled animation.
                var bindRest = AvatarTPose(instance, avatar);
                report.AppendLine("tpose    : " + bindRest.Count + " bone(s) composed from humanDescription");

                var hd = avatar.humanDescription;
                report.AppendLine("humanDesc: skeleton=" + (hd.skeleton == null ? -1 : hd.skeleton.Length) +
                                  " human=" + (hd.human == null ? -1 : hd.human.Length));

                WriteAvatarJson(Path.Combine(outDir, "avatar.json"), PrefabPath, avatar.name, bones, bindRest);

                var resolved = new List<AnimationClip>();
                var missing = new List<string>();
                foreach (var name in wanted)
                {
                    var clip = ResolveClip(name);
                    if (clip == null) missing.Add(name);
                    else resolved.Add(clip);
                }
                if (missing.Count > 0)
                    report.AppendLine("MISSING  : " + string.Join(", ", missing));
                if (resolved.Count == 0)
                    return EditorJobResult.Failure("none of the requested clips resolved under " + ClipRoot,
                        report.ToString());

                foreach (var clip in resolved.Take(MaxClips))
                {
                    var clipReport = SampleClip(instance, bones, clip, Path.Combine(sampleDir, clip.name + ".json"));
                    written.Add(clip.name);
                    report.AppendLine(clipReport);
                }

                report.AppendLine("WROTE    : " + written.Count + " clip(s) -> " + sampleDir);
                File.WriteAllText(Path.Combine(outDir, "sample-summary.txt"), report.ToString());
                return EditorJobResult.Success(report.ToString());
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(outDir, "sample-error.txt"), ex.ToString());
                return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, report.ToString());
            }
            finally
            {
                SceneManager.SetActiveScene(active);
                if (scratch.IsValid())
                {
                    // The instance dirties the scratch scene; clearing the flag keeps CloseScene from
                    // raising a save prompt for a scene that exists only to hold a sampler host.
                    SceneDirtiness.ClearForTests("uma clip sampling");
                    EditorSceneManager.CloseScene(scratch, true);
                }
            }
        }

        // ------------------------------------------------------------------ bones

        private readonly struct BoneRef
        {
            public readonly string Name;
            public readonly string Parent;
            public readonly int Depth;
            public readonly Transform Transform;

            public BoneRef(string name, string parent, int depth, Transform transform)
            {
                Name = name;
                Parent = parent;
                Depth = depth;
                Transform = transform;
            }
        }

        private static List<BoneRef> CollectBones(GameObject instance)
        {
            var all = instance.GetComponentsInChildren<Transform>(true);
            return all
                .Select(t => new BoneRef(t.name, t.parent != null ? t.parent.name : null, Depth(t), t))
                .OrderBy(b => b.Depth)
                .ToList();
        }

        private static int Depth(Transform t)
        {
            var d = 0;
            while (t.parent != null) { d++; t = t.parent; }
            return d;
        }

        /// <summary>Bone name -> T-pose world transform, composed from the avatar's human description.</summary>
        /// <remarks>
        ///     `humanDescription.skeleton` holds each bone's local transform in the T-pose the avatar
        ///     retargets against, including the rotation-only wrapper bones (Root, Global, Position) whose
        ///     frame the meshes were authored in. Composing down the same hierarchy the animation is
        ///     sampled on keeps the rest and the samples in ONE frame - the mistake that costs a run is
        ///     mixing a mesh-space bind pose with hierarchy-space transforms.
        /// </remarks>
        private static Dictionary<string, (Vector3 p, Quaternion q)> AvatarTPose(GameObject instance,
            Avatar avatar)
        {
            var result = new Dictionary<string, (Vector3, Quaternion)>();
            var skel = avatar.humanDescription.skeleton;
            if (skel == null || skel.Length == 0)
                return result;

            var local = new Dictionary<string, (Vector3 p, Quaternion q, Vector3 s)>();
            foreach (var b in skel)
                local[b.name] = (b.position, b.rotation, b.scale);

            var world = new Dictionary<Transform, (Vector3 p, Quaternion q, Vector3 s)>();
            foreach (var t in instance.GetComponentsInChildren<Transform>(true).OrderBy(Depth))
            {
                var l = local.TryGetValue(t.name, out var found)
                    ? found
                    : (p: t.localPosition, q: t.localRotation, s: t.localScale);

                if (t.parent == null || !world.TryGetValue(t.parent, out var pw))
                {
                    world[t] = l;
                }
                else
                {
                    world[t] = (pw.p + pw.q * Vector3.Scale(pw.s, l.p),
                                pw.q * l.q,
                                Vector3.Scale(pw.s, l.s));
                }
                result[t.name] = (world[t].p, world[t].q);
            }
            return result;
        }

        // ------------------------------------------------------------------ clip resolution

        private static AnimationClip ResolveClip(string requested)
        {
            var guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { ClipRoot });
            var paths = guids.Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            // Exact file stem first, then the `Armature_` prefix the library uses, then a prefix match
            // that tolerates the duplicate suffix Unity appended ("Armature_Death01 1").
            var stems = paths.Select(p => Path.GetFileNameWithoutExtension(p)).ToArray();
            var probes = new[] { requested, "Armature_" + requested };

            foreach (var probe in probes)
            {
                var hit = Array.IndexOf(stems, probe);
                if (hit >= 0) return AssetDatabase.LoadAssetAtPath<AnimationClip>(paths[hit]);
            }
            foreach (var probe in probes)
            {
                var hit = Array.FindIndex(stems, s => s.StartsWith(probe, StringComparison.OrdinalIgnoreCase));
                if (hit >= 0) return AssetDatabase.LoadAssetAtPath<AnimationClip>(paths[hit]);
            }
            return null;
        }

        // ------------------------------------------------------------------ sampling

        private static string SampleClip(GameObject instance, List<BoneRef> bones, AnimationClip clip,
            string path)
        {
            var fps = clip.frameRate > 0.01f ? clip.frameRate : 30f;
            var frames = Mathf.Clamp(Mathf.RoundToInt(clip.length * fps) + 1, 2, MaxFramesPerClip);
            var n = bones.Count;

            var pos = new Vector3[frames][];
            var rot = new Quaternion[frames][];
            for (var f = 0; f < frames; f++)
            {
                pos[f] = new Vector3[n];
                rot[f] = new Quaternion[n];
            }

            AnimationMode.StartAnimationMode();
            try
            {
                for (var f = 0; f < frames; f++)
                {
                    var t = Mathf.Min(f / fps, clip.length);
                    AnimationMode.SampleAnimationClip(instance, clip, t);
                    for (var b = 0; b < n; b++)
                    {
                        var tr = bones[b].Transform;
                        pos[f][b] = tr.position;
                        rot[f][b] = tr.rotation;
                    }
                }
            }
            finally
            {
                AnimationMode.StopAnimationMode();
            }

            // Only bones that actually move are written. A bone that is held still for the whole clip
            // carries no information - the rest snapshot already describes it - and dropping it keeps
            // the JSON (and the Blender keyframes) to the ~85 bones a Humanoid clip really drives.
            var moving = new List<int>();
            var travel = new float[n];
            for (var b = 0; b < n; b++)
            {
                var moves = false;
                for (var f = 1; f < frames; f++)
                {
                    var d = Vector3.Distance(pos[f][b], pos[0][b]);
                    if (d > travel[b]) travel[b] = d;
                    if (d > MoveEpsilonMetres ||
                        Quaternion.Angle(rot[f][b], rot[0][b]) > MoveEpsilonDegrees)
                        moves = true;
                }
                if (moves) moving.Add(b);
            }

            var worst = moving.Count == 0
                ? 0f
                : moving.Max(b => travel[b]);

            WriteClipJson(path, clip, fps, frames, bones, pos, rot, moving, travel);

            return string.Format(CultureInfo.InvariantCulture,
                "{0,-24} len={1,5:F2}s fps={2,5:F1} frames={3,3} moving={4,3}/{5} worstTravel={6:F3}m",
                clip.name, clip.length, fps, frames, moving.Count, n, worst);
        }

        // ------------------------------------------------------------------ json

        private static void WriteAvatarJson(string path, string prefabPath, string avatarName,
            List<BoneRef> bones, Dictionary<string, (Vector3 p, Quaternion q)> bindRest)
        {
            var sb = new StringBuilder(64 * 1024);
            sb.Append("{\n");
            sb.Append(" \"generatedUtc\": \"").Append(DateTime.UtcNow.ToString("o")).Append("\",\n");
            sb.Append(" \"prefab\": \"").Append(prefabPath).Append("\",\n");
            sb.Append(" \"avatar\": \"").Append(avatarName).Append("\",\n");
            sb.Append(" \"boneCount\": ").Append(bones.Count).Append(",\n");

            sb.Append(" \"bones\": [\n");
            for (var i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                sb.Append("  {\"name\": \"").Append(b.Name).Append("\", \"parent\": ");
                sb.Append(b.Parent == null ? "null" : "\"" + b.Parent + "\"");
                sb.Append(", \"depth\": ").Append(b.Depth).Append("}");
                sb.Append(i == bones.Count - 1 ? "\n" : ",\n");
            }
            sb.Append(" ],\n");

            sb.Append(" \"rest\": {\n");
            for (var i = 0; i < bones.Count; i++)
            {
                var t = bones[i].Transform;
                Vector3 p;
                Quaternion q;
                string src;
                if (bindRest != null && bindRest.TryGetValue(t.name, out var bound))
                {
                    p = bound.p;
                    q = bound.q;
                    src = "bind";
                }
                else
                {
                    p = t.position;
                    q = t.rotation;
                    src = "stored";
                }

                sb.Append("  \"").Append(bones[i].Name).Append("\": {\"p\": ");
                AppendVec3(sb, p);
                sb.Append(", \"q\": ");
                AppendQuat(sb, q);
                sb.Append(", \"src\": \"").Append(src).Append("\"}");
                sb.Append(i == bones.Count - 1 ? "\n" : ",\n");
            }
            sb.Append(" }\n}\n");
            File.WriteAllText(path, sb.ToString());
        }

        private static void WriteClipJson(string path, AnimationClip clip, float fps, int frames,
            List<BoneRef> bones, Vector3[][] pos, Quaternion[][] rot, List<int> moving, float[] travel)
        {
            var sb = new StringBuilder(256 * 1024);
            sb.Append("{\n");
            sb.Append(" \"clip\": \"").Append(clip.name).Append("\",\n");
            sb.Append(" \"asset\": \"").Append(AssetDatabase.GetAssetPath(clip)).Append("\",\n");
            sb.Append(" \"length\": ").Append(F(clip.length)).Append(",\n");
            sb.Append(" \"frameRate\": ").Append(F(fps)).Append(",\n");
            sb.Append(" \"frames\": ").Append(frames).Append(",\n");
            sb.Append(" \"movingBones\": ").Append(moving.Count).Append(",\n");
            sb.Append(" \"tracks\": {\n");

            for (var m = 0; m < moving.Count; m++)
            {
                var b = moving[m];
                sb.Append("  \"").Append(bones[b].Name).Append("\": {\n");
                sb.Append("   \"travel\": ").Append(F(travel[b])).Append(",\n");

                sb.Append("   \"p\": [");
                for (var f = 0; f < frames; f++)
                {
                    if (f > 0) sb.Append(',');
                    AppendVec3(sb, pos[f][b], "[", "]");
                }
                sb.Append("],\n");

                sb.Append("   \"q\": [");
                for (var f = 0; f < frames; f++)
                {
                    if (f > 0) sb.Append(',');
                    AppendQuat(sb, rot[f][b], "[", "]");
                }
                sb.Append("]\n  }");
                sb.Append(m == moving.Count - 1 ? "\n" : ",\n");
            }

            sb.Append(" }\n}\n");
            File.WriteAllText(path, sb.ToString());
        }

        private static string F(float v) => v.ToString("G9", CultureInfo.InvariantCulture);

        private static void AppendVec3(StringBuilder sb, Vector3 v, string open = "[", string close = "]")
        {
            sb.Append(open).Append(F(v.x)).Append(',').Append(F(v.y)).Append(',').Append(F(v.z)).Append(close);
        }

        private static void AppendQuat(StringBuilder sb, Quaternion q, string open = "[", string close = "]")
        {
            sb.Append(open).Append(F(q.x)).Append(',').Append(F(q.y)).Append(',').Append(F(q.z))
                .Append(',').Append(F(q.w)).Append(close);
        }
    }
}
#endif
