#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Bakes UAL Humanoid clips into UMA-native AnimationClips, using Unity itself as the retargeter.
    /// </summary>
    /// <remarks>
    ///     HOW THIS WORKS. A UAL clip is Humanoid, authored on a 65-bone UE4 Mannequin. A UMA character has a
    ///     153-bone skeleton with completely different bone names. Unity's Humanoid avatar already knows how to
    ///     translate between them - that is what makes the sword slash play today - so the retarget does not need
    ///     to be rebuilt in Blender or anywhere else. This samples the retargeted pose off the live character and
    ///     writes it straight back out as curves bound to UMA's own bone paths:
    ///
    ///         type=Transform  path='Hips/Spine/Spine1/RightArm/RightForeArm/RightHand'  prop='m_LocalRotation.x'
    ///
    ///     The result is an ordinary Generic clip that any UMA character plays with no avatar involved.
    ///
    ///     WHY ONLY THE DRIVEN BONES. The avatar fills 53 of Unity's 55 human slots, and UMA's rig has 153 bones
    ///     because it carries a facial rig and a set of twist/adjust bones for deformation. Keying the ~100 bones
    ///     the avatar never touches would write constant rest values into every clip - measured, that is 65% of
    ///     the file size for no motion. Only the bones that actually resolve through the avatar are keyed.
    ///
    ///     WHY IT MUST RUN IN PLAY MODE. UMA builds the character's avatar at runtime. The .asset templates under
    ///     MechanimTemplates hold NO mapping at all (measured: m_HumanDescription.m_Human is empty), so there is
    ///     no edit-mode avatar to retarget against.
    /// </remarks>
    public static class UalToUmaClipBaker
    {
        public const string OutputFolder = "Assets/02_Shared/Animations/UMA_Baked";

        /// <summary>Zombie clips, baked against a ZOMBIE skeleton rather than the UMA one.</summary>
        /// <remarks>
        ///     ZOMBIES ARE NOT UMA. Measured: a zombie avatar fills 22 human slots over a 27-bone skeleton, while
        ///     the player's UMA rig fills 53 slots over 153 bones. Baked curves are bound by bone PATH, so a clip
        ///     baked against the UMA hierarchy contains paths no zombie has and simply will not play. The zombie
        ///     set therefore gets its own output folder and its own target.
        /// </remarks>
        public const string ZombieOutputFolder = "Assets/02_Shared/Animations/Zombie_Baked";

        private const int BakeFrameRate = 30;

        /// <summary>How many clips a single run will bake. Bounded so a mistake cannot run away.</summary>
        private const int MaxClipsPerRun = 200;

        /// <summary>
        ///     The clips baked in the first pass: UAL2's combat and movement sets.
        /// </summary>
        /// <remarks>
        ///     Chosen for what the game actually needs now - a sword moveset and the locomotion to go with it -
        ///     rather than all 134 clips. Expanding this list is a one-line change; the bake tool is the work,
        ///     running it is the loop.
        /// </remarks>
        private static readonly string[] SwordAndCombat =
        {
            // Sword - light chain
            "Sword_Light_A", "Sword_Light_B", "Sword_Light_C", "Sword_Light_D",
            "Sword_Light_A_Rec", "Sword_Light_B_Rec", "Sword_Light_Combo",
            // Sword - regular chain
            "Sword_Regular_A", "Sword_Regular_B", "Sword_Regular_C",
            "Sword_Regular_A_Rec", "Sword_Regular_B_Rec", "Sword_Regular_Combo",
            // Sword - heavy chain
            "Sword_Heavy_A", "Sword_Heavy_B", "Sword_Heavy_C", "Sword_Heavy_D",
            "Sword_Heavy_A_Rec", "Sword_Heavy_B_Rec", "Sword_Heavy_C_Rec", "Sword_Heavy_Combo",
            // Sword - defence and specials. NB the suffixes are 'Up' and 'Dash', not 'UpperCut_RM'/'Dash_RM':
            // the _RM (root motion) variants are not separate clips in this export, and guessing those names
            // silently skipped them on the first pass.
            "Sword_Block", "Sword_UpperCut_Up", "Sword_Dash", "Sword_GroundPound",
            // Sword - aerial
            "Sword_Aerial_A", "Sword_Aerial_B", "Sword_Aerial_A_Rec",
            "Sword_Aerial_Combo_Loop", "Sword_Aerial_Idle_Loop"
        };

        private static readonly string[] Movement =
        {
            "Idle_FoldArms_Loop", "Idle_Lantern_Loop", "Idle_Rail_Loop",
            "Walk_Fwd_Loop", "Walk_Bwd_Loop", "Walk_L_Loop", "Walk_R_Loop",
            "Walk_Fwd_R_Loop", "Walk_Bwd_L_Loop", "Walk_Bwd_R_Loop", "Walk_Carry_Loop",
            "Sprint_Shield_Loop",
            "Jump_Land", "Jump_Start", "NinjaJump_Start", "NinjaJump_Land", "NinjaJump_Double",
            "LiftAir_Fall_Impact", "LiftAir_Idle_Loop",
            "Slide_Start", "Slide_Loop", "Slide_Exit",
            "WallRun_L_Loop", "WallRun_R_Loop", "WallRun_Jump_L", "WallRun_Jump_R"
        };

        /// <summary>
        ///     UAL2's zombie set. The attack clips are named Bite and Scratch; there are NO death or hit-reaction
        ///     clips in this library, so those states still need another source.
        /// </summary>
        private static readonly string[] Zombie =
        {
            "Zombie_Idle_Loop",
            "Zombie_Walk_Fwd_Loop", "Zombie_Walk_Bwd_Loop",
            "Zombie_Walk_L_Loop", "Zombie_Walk_R_Loop",
            "Zombie_Run_Fwd_Loop", "Zombie_Run_Bwd_Loop",
            "Zombie_Run_L_Loop", "Zombie_Run_R_Loop",
            "Zombie_Bite", "Zombie_Scratch", "Zombie_Spawn"
        };

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "bake-report.txt");

        /// <summary>Bakes the PLAYER set (sword + movement) against the live UMA character.</summary>
        public static string Run()
        {
            return RunTarget(BakeTarget.Player);
        }

        /// <summary>Bakes the ZOMBIE set against a live zombie.</summary>
        public static string RunZombies()
        {
            return RunTarget(BakeTarget.Zombie);
        }

        /// <summary>
        ///     Verifies baked clips against a THROWAWAY skeleton built from the clips' own bone paths.
        /// </summary>
        /// <remarks>
        ///     WHY NOT THE LIVE CHARACTER. Sampling onto the real player in play mode produced identical travel
        ///     figures for every clip (max=1.2860, min=0.91262 across six different animations), because the
        ///     character's AnimatorController is also driving that skeleton and Rebind does not reliably win the
        ///     argument inside a single editor frame. A number that does not vary between a 2.5 s idle and a jump
        ///     is measuring the rig, not the clips.
        ///
        ///     Building a bare hierarchy from the clip's OWN binding paths removes every source of interference:
        ///     no Animator, no controller, no avatar, and - critically - it also proves the paths are complete.
        ///     A clip whose paths cannot be reconstructed is a clip that will not play on anything.
        ///
        ///     This needs no play mode, so it can run any time.
        /// </remarks>
        public static string Verify()
        {
            var report = new StringBuilder();
            report.AppendLine("BAKED CLIP VERIFICATION (isolated skeleton)");
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();

            VerifyFolder(report, OutputFolder, "PLAYER / UMA");
            VerifyFolder(report, ZombieOutputFolder, "ZOMBIE");

            Write(report);
            return report.ToString();
        }

        private static void VerifyFolder(StringBuilder report, string folder, string label)
        {
            report.AppendLine("==================================================================");
            report.AppendLine("  " + label + "   " + folder);
            report.AppendLine("==================================================================");

            var guids = AssetDatabase.FindAssets("t:AnimationClip", new[] { folder });
            if (guids.Length == 0) { report.AppendLine("  no clips found"); report.AppendLine(); return; }

            var all = new List<AnimationClip>();
            foreach (var g in guids)
            {
                var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(g));
                if (c != null) all.Add(c);
            }
            all.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal));

            // EVERY clip, not a prefix. `all` is sorted by name, and this used to take the first eight of it -
            // so the VERDICT below was computed from the same eight alphabetical names on every run ("three
            // idles and a jump group" for the player folder) and the other 51 clips could never fail. The
            // per-clip cost is one 20-sample SampleAnimation, cheap next to a VERDICT covering 14% of the set.
            report.AppendLine("  clips in folder = " + all.Count + "   verifying all");
            report.AppendLine();
            report.AppendLine("  clip                          len   bones  keys    curves  moved  maxTravel  animated");
            report.AppendLine("  " + new string('-', 96));

            var totalKeys = 0L;
            var totalBytes = 0L;
            var allAnimate = true;
            var noMotion = new List<string>();

            foreach (var c in all)
            {
                var bindings = AnimationUtility.GetCurveBindings(c);
                var keys = 0;
                foreach (var b in bindings)
                {
                    var curve = AnimationUtility.GetEditorCurve(c, b);
                    if (curve != null) keys += curve.length;
                }
                totalKeys += keys;

                var fi = new FileInfo(AssetDatabase.GetAssetPath(c));
                if (fi.Exists) totalBytes += fi.Length;
            }

            foreach (var clip in all)
            {
                var bindings = AnimationUtility.GetCurveBindings(clip);
                if (bindings.Length == 0)
                {
                    report.AppendLine("  " + clip.name.PadRight(30) + "NO BINDINGS");
                    allAnimate = false;
                    noMotion.Add(clip.name + " (no bindings)");
                    continue;
                }

                // Build a transform per distinct path. Order does not matter; sampling resolves by path.
                var paths = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var b in bindings)
                {
                    var p = b.path ?? string.Empty;
                    if (seen.Add(p)) paths.Add(p);
                }

                var holder = new GameObject("__bake_verify__");
                try
                {
                    foreach (var p in paths)
                    {
                        var t = holder.transform;
                        if (string.IsNullOrEmpty(p)) continue;
                        foreach (var segment in p.Split('/'))
                        {
                            var child = t.Find(segment);
                            if (child == null)
                            {
                                var go = new GameObject(segment);
                                go.transform.SetParent(t, false);
                                child = go.transform;
                            }
                            t = child;
                        }
                    }

                    var keys = 0;
                    foreach (var b in bindings)
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve != null) keys += curve.length;
                    }

                    // Travel is measured on the LEAF-most transform, which inherits every ancestor's motion.
                    var observed = holder.transform;
                    var deepest = 0;
                    foreach (var t in holder.GetComponentsInChildren<Transform>())
                    {
                        var depth = 0;
                        var cur = t;
                        while (cur.parent != null && cur.parent != holder.transform) { depth++; cur = cur.parent; }
                        if (depth >= deepest && t != holder.transform) { deepest = depth; observed = t; }
                    }

                    var start = observed.position;
                    var maxTravel = 0f;
                    const int Samples = 20;
                    for (var s = 0; s <= Samples; s++)
                    {
                        clip.SampleAnimation(holder, clip.length * s / Samples);
                        var d = Vector3.Distance(start, observed.position);
                        if (d > maxTravel) maxTravel = d;
                    }

                    // Count how many of the sampled bones actually moved, by checking each path's transform.
                    var movedBones = 0;
                    var probes = new List<Transform>();
                    foreach (var t in holder.GetComponentsInChildren<Transform>())
                        if (t != holder.transform && t.childCount == 0) probes.Add(t);

                    var starts = new Vector3[probes.Count];
                    for (var i = 0; i < probes.Count; i++) starts[i] = probes[i].position;

                    for (var s = 0; s <= Samples; s++)
                    {
                        clip.SampleAnimation(holder, clip.length * s / Samples);
                        for (var i = 0; i < probes.Count; i++)
                        {
                            if (Vector3.Distance(starts[i], probes[i].position) <= 0.002f) continue;
                            starts[i] = new Vector3(float.MaxValue, 0f, 0f);       // mark as moved
                        }
                    }

                    for (var i = 0; i < probes.Count; i++)
                        if (starts[i].x > 1e6f) movedBones++;

                    var animates = movedBones > 0;
                    if (!animates) { allAnimate = false; noMotion.Add(clip.name); }

                    report.AppendLine("  " + clip.name.PadRight(30)
                        + clip.length.ToString("F2").PadRight(6)
                        + paths.Count.ToString().PadRight(7)
                        + keys.ToString().PadRight(8)
                        + bindings.Length.ToString().PadRight(8)
                        + movedBones.ToString().PadRight(7)
                        + maxTravel.ToString("F4").PadRight(11)
                        + (animates ? "YES" : "*** NO ***"));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(holder);
                }
            }

            report.AppendLine();
            report.AppendLine("  clips=" + all.Count + "  total keys=" + totalKeys
                + "  source size=" + (totalBytes / 1048576f).ToString("F1") + " MB"
                + "  mean keys/clip=" + (all.Count > 0 ? totalKeys / all.Count : 0));
            report.AppendLine("  VERDICT: " + (allAnimate
                ? "every clip in the folder animates its skeleton"
                : "*** " + noMotion.Count + " clip(s) do NOT animate: " + string.Join(", ", noMotion) + " ***"));
            report.AppendLine();
        }


        private enum BakeTarget
        {
            Player,
            Zombie
        }

        /// <summary>Bakes everything in the manifest. Idempotent: re-running overwrites the same assets.</summary>
        private static string RunTarget(BakeTarget target)
        {
            var report = new StringBuilder();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            report.AppendLine("UAL -> NATIVE CLIP BAKE   [" + target + "]");
            report.AppendLine("  time      = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("  isPlaying = " + Application.isPlaying);
            report.AppendLine();

            Animator animator = null;

            if (target == BakeTarget.Player)
            {
                Unit player = null;
                foreach (var u in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                    if (u != null && u.Role == UnitRole.Player) player = u;

                if (player == null)
                {
                    report.AppendLine("NO LIVE PLAYER - baking needs play mode (UMA builds the avatar at runtime).");
                    Write(report);
                    return report.ToString();
                }
                animator = player.GetComponentInChildren<Animator>();
            }
            else
            {
                // A zombie is a Zombie-role Unit. The rig is a plain humanoid, not UMA.
                Unit zombie = null;
                foreach (var u in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                    if (u != null && u.Role == UnitRole.Zombie) { zombie = u; break; }

                if (zombie == null)
                {
                    report.AppendLine("NO LIVE ZOMBIE - baking needs play mode.");
                    Write(report);
                    return report.ToString();
                }
                report.AppendLine("zombie = " + zombie.name);
                animator = zombie.GetComponentInChildren<Animator>();
            }

            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            {
                report.AppendLine("target animator is not a usable humanoid");
                Write(report);
                return report.ToString();
            }

            var roots = animator.gameObject;
            report.AppendLine("animator object = " + roots.name);
            report.AppendLine("avatar          = " + animator.avatar.name
                + "   slots=" + animator.avatar.humanDescription.human.Length);
            report.AppendLine();

            // ---- 1. the bones the avatar actually drives, with their binding paths ----------------------
            var drivenBones = new List<(HumanBodyBones Slot, Transform Bone, string Path)>();
            var seenPaths = new HashSet<string>(StringComparer.Ordinal);
            var unresolved = 0;

            for (var i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var slot = (HumanBodyBones)i;
                var bone = animator.GetBoneTransform(slot);
                if (bone == null) { unresolved++; continue; }

                var path = BuildPath(roots.transform, bone);
                if (!seenPaths.Add(path)) continue;                 // two slots can name the same bone
                drivenBones.Add((slot, bone, path));
            }

            report.AppendLine("=== DRIVEN BONES ===");
            report.AppendLine("  slots resolved   = " + drivenBones.Count);
            report.AppendLine("  slots unresolved = " + unresolved);
            report.AppendLine("  distinct bones   = " + drivenBones.Count);
            report.AppendLine();

            if (drivenBones.Count == 0)
            {
                report.AppendLine("no driven bones resolved; nothing to bake");
                Write(report);
                return report.ToString();
            }

            // ---- 2. bake each clip in the manifest -----------------------------------------------------
            var manifest = new List<string>();
            if (target == BakeTarget.Player)
            {
                manifest.AddRange(SwordAndCombat);
                manifest.AddRange(Movement);
            }
            else
            {
                manifest.AddRange(Zombie);
            }

            var outputFolder = target == BakeTarget.Zombie ? ZombieOutputFolder : OutputFolder;

            report.AppendLine("=== CLIP MANIFEST ===");
            report.AppendLine("  requested = " + manifest.Count);
            report.AppendLine("  output    = " + outputFolder);

            Directory.CreateDirectory(outputFolder);
            AssetDatabase.Refresh();

            // ONE lookup table for the whole run, built after the refresh so these are the clip objects the
            // bake actually reads. FindUalClip used to call LoadAllAssetsAtPath on UAL2 for every manifest
            // entry - and on UAL1 too on a miss, up to 112 full sub-asset enumerations per player bake.
            var ualIndex = BuildUalIndex();
            report.AppendLine("  ual index = " + ualIndex.Count + " clips from " + UalClipSources.Length + " FBXs");
            report.AppendLine();

            var baked = 0;
            var missing = new List<string>();
            var failed = new List<string>();
            var totalFrames = 0L;
            var totalCurves = 0L;

            foreach (var clipName in manifest)
            {
                if (baked >= MaxClipsPerRun)
                {
                    report.AppendLine("  hit the " + MaxClipsPerRun + " clip ceiling; stopping");
                    break;
                }

                var source = FindUalClip(ualIndex, clipName);
                if (source == null) { missing.Add(clipName); continue; }

                try
                {
                    var result = BakeOne(animator, roots, drivenBones, source, clipName, outputFolder);
                    baked++;
                    totalFrames += result.Frames;
                    totalCurves += result.Curves;
                    report.AppendLine("  OK   " + clipName.PadRight(28)
                        + source.length.ToString("F2") + "s  frames=" + result.Frames
                        + "  curves=" + result.Curves
                        + "  skipped=" + result.SkippedChannels);
                }
                catch (Exception ex)                                            // noqa: BLE001 - report and continue
                {
                    failed.Add(clipName + " (" + ex.GetType().Name + ": " + ex.Message + ")");
                    report.AppendLine("  FAIL " + clipName + " -> " + ex.Message);
                }
            }

            animator.Rebind();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // ---- 3. report -----------------------------------------------------------------------------
            stopwatch.Stop();
            report.AppendLine();
            report.AppendLine("=== RESULT ===");
            report.AppendLine("  baked        = " + baked);
            report.AppendLine("  missing      = " + missing.Count
                + (missing.Count > 0 ? ": " + string.Join(", ", missing) : ""));
            report.AppendLine("  failed       = " + failed.Count
                + (failed.Count > 0 ? ": " + string.Join("; ", failed) : ""));
            report.AppendLine("  total frames = " + totalFrames);
            report.AppendLine("  total curves = " + totalCurves);
            report.AppendLine("  elapsed      = " + stopwatch.Elapsed.TotalSeconds.ToString("F1") + "s");
            report.AppendLine("  output       = " + outputFolder);
            Write(report);
            return report.ToString();
        }

        private readonly struct BakeResult
        {
            public readonly int Frames;
            public readonly int Curves;
            public readonly int SkippedChannels;

            public BakeResult(int frames, int curves, int skippedChannels)
            {
                Frames = frames;
                Curves = curves;
                SkippedChannels = skippedChannels;
            }
        }

        /// <summary>Bakes a single clip by sampling the retargeted pose frame by frame.</summary>
        private static BakeResult BakeOne(
            Animator animator,
            GameObject roots,
            List<(HumanBodyBones Slot, Transform Bone, string Path)> bones,
            AnimationClip source,
            string outputName,
            string outputFolder)
        {
            var frameCount = Mathf.Max(2, Mathf.CeilToInt(source.length * BakeFrameRate));
            var times = new float[frameCount + 1];
            for (var i = 0; i <= frameCount; i++) times[i] = source.length * i / frameCount;

            // One buffer per bone per channel, filled across the timeline and converted to curves afterwards.
            var boneCount = bones.Count;
            var positions = new Vector3[boneCount][];
            var rotations = new Quaternion[boneCount][];

            for (var b = 0; b < boneCount; b++)
            {
                positions[b] = new Vector3[times.Length];
                rotations[b] = new Quaternion[times.Length];
            }

            // Sampling writes the retargeted pose onto the live skeleton, so read each bone immediately.
            for (var f = 0; f < times.Length; f++)
            {
                source.SampleAnimation(roots, times[f]);

                for (var b = 0; b < boneCount; b++)
                {
                    var bone = bones[b].Bone;
                    positions[b][f] = bone.localPosition;
                    rotations[b][f] = bone.localRotation;
                }
            }

            var clip = new AnimationClip { name = outputName, frameRate = BakeFrameRate };
            var curveCount = 0;
            var skippedChannels = 0;

            for (var b = 0; b < boneCount; b++)
            {
                var path = bones[b].Path;

                // A channel that never changes is a constant, and a constant is what the skeleton already IS
                // at rest - writing it costs tens of thousands of keyframes per clip and changes nothing.
                //
                // This is not a micro-optimisation. Measured on the first pass: a 2.5 second idle came out at
                // 13 MB, because all 53 bones had localPosition keyed when almost none of them translate, and
                // every key carried tangents. Only channels that actually move are written.
                if (ChannelVaries(positions[b], v => v.x, PositionEpsilon))
                {
                    AddCurve(clip, path, "m_LocalPosition.x", times, positions[b], v => v.x);
                    curveCount++;
                }
                else skippedChannels++;

                if (ChannelVaries(positions[b], v => v.y, PositionEpsilon))
                {
                    AddCurve(clip, path, "m_LocalPosition.y", times, positions[b], v => v.y);
                    curveCount++;
                }
                else skippedChannels++;

                if (ChannelVaries(positions[b], v => v.z, PositionEpsilon))
                {
                    AddCurve(clip, path, "m_LocalPosition.z", times, positions[b], v => v.z);
                    curveCount++;
                }
                else skippedChannels++;

                // Rotation is written as a quaternion, so the four components are treated as a unit: if the
                // rotation moves at all, all four are needed to describe it.
                if (RotationVaries(rotations[b]))
                {
                    AddCurve(clip, path, "m_LocalRotation.x", times, rotations[b], v => v.x);
                    AddCurve(clip, path, "m_LocalRotation.y", times, rotations[b], v => v.y);
                    AddCurve(clip, path, "m_LocalRotation.z", times, rotations[b], v => v.z);
                    AddCurve(clip, path, "m_LocalRotation.w", times, rotations[b], v => v.w);
                    curveCount += 4;
                }
                else skippedChannels += 4;
            }

            // Reduce the key count before saving. Sampling writes a key on every frame, but most of those keys
            // sit on a straight line between their neighbours and carry no information. The reduction happens
            // inside AddCurve, on each curve's own value range.
            var assetPath = outputFolder + "/" + outputName + ".anim";

            // OVERWRITE IN PLACE - NEVER DeleteAsset THEN CreateAsset. A deleted clip's GUID is re-minted, and
            // every AnimatorController state holding the old reference goes null. CopySerialized keeps both.
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(clip, assetPath);
            }
            else
            {
                EditorUtility.CopySerialized(clip, existing);
                EditorUtility.SetDirty(existing);
            }

            // CopySerialized above copies the source clip's DEFAULT m_AnimationClipSettings onto the
            // destination, loopTime included, so the real "Loop Time" flag is written here - on the object
            // that is actually saved, exactly as UalToProjectShape does it for the converted set.
            ApplyLoopTime(existing != null ? existing : clip, outputName);

            // times holds frameCount + 1 samples (both ends inclusive), so the frame count is one less.
            return new BakeResult(times.Length - 1, curveCount, skippedChannels);
        }

        /// <summary>Writes the real "Loop Time" flag on a clip that has just been written to an asset.</summary>
        /// <remarks>
        ///     TWO INDEPENDENT LOOPING NOTIONS, and only one of them makes an Animator state loop. wrapMode says
        ///     how the clip is SAMPLED past its ends - SampleAnimation and the preview honour it - while
        ///     AnimationClipSettings.loopTime is the "Loop Time" checkbox the Animator honours. A generated clip
        ///     carries loopTime = false, so without this every _Loop clip baked here plays once and stops.
        ///     ClipLoopSettings writes the same flag on its folders, and UalToProjectShape.ApplyLoopTime does it
        ///     for the converted set; this is the bake path's copy of that same fix.
        /// </remarks>
        private static void ApplyLoopTime(AnimationClip clip, string clipName)
        {
            var shouldLoop = clipName.EndsWith("_Loop", StringComparison.OrdinalIgnoreCase);

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            if (settings.loopTime != shouldLoop)
            {
                settings.loopTime = shouldLoop;
                settings.loopBlend = shouldLoop;
                settings.loopBlendOrientation = false;
                settings.loopBlendPositionY = false;
                settings.loopBlendPositionXZ = false;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
            }

            // Still set, because it is what SampleAnimation and the preview honour. It is just not sufficient.
            clip.wrapMode = shouldLoop ? WrapMode.Loop : WrapMode.Default;
            EditorUtility.SetDirty(clip);
        }

        /// <summary>
        ///     Allowed error when dropping redundant keys.
        /// </summary>
        /// <remarks>
        ///     0.001 for a quaternion component is far below anything visible, and it is the value Unity's own
        ///     animation compression uses as a sensible default. Tiny as it is, it removes the vast majority of
        ///     per-frame keys, because a sampled curve is nearly linear between poses.
        /// </remarks>
        private const float KeyReductionError = 0.001f;

        /// <summary>Position channels move by fractions of a millimetre when they move at all.</summary>
        private const float PositionEpsilon = 0.0001f;

        /// <summary>True when any component of a position channel departs from its first sample.</summary>
        private static bool ChannelVaries(Vector3[] samples, Func<Vector3, float> selector, float epsilon)
        {
            var first = selector(samples[0]);
            for (var i = 1; i < samples.Length; i++)
                if (Mathf.Abs(selector(samples[i]) - first) > epsilon) return true;
            return false;
        }

        /// <summary>
        ///     True when the rotation changes anywhere in the clip, compared as an ANGLE so a quaternion sign
        ///     flip (q and -q are the same rotation) is not mistaken for motion.
        /// </summary>
        private static bool RotationVaries(Quaternion[] samples)
        {
            var first = samples[0];
            for (var i = 1; i < samples.Length; i++)
            {
                var dot = Mathf.Abs(Quaternion.Dot(first, samples[i]));
                var angle = 2f * Mathf.Acos(Mathf.Clamp(dot, 0f, 1f)) * Mathf.Rad2Deg;
                if (angle > 0.05f) return true;
            }
            return false;
        }

        private static AnimationCurve AddCurve<T>(
            AnimationClip clip,
            string path,
            string property,
            float[] times,
            T[] values,
            Func<T, float> selector)
        {
            var samples = new float[times.Length];

            for (var i = 0; i < times.Length; i++)
                samples[i] = selector(values[i]);

            // LINEAR KEYS, NOT SMOOTHED TANGENTS. A baked pose sequence already samples every frame, so the
            // curve needs no reconstruction between keys. Smooth tangents store an in-slope, an out-slope and
            // weights on EVERY key, which measured at 281 bytes per key object in the .anim YAML - the single
            // largest contributor to the file size, for interpolation the sampling already provides.
            var keys = ReduceLinear(times, samples);

            var curve = new AnimationCurve(keys);

            var binding = new EditorCurveBinding
            {
                type = typeof(Transform),
                path = path,
                propertyName = property
            };

            AnimationUtility.SetEditorCurve(clip, binding, curve);
            return curve;
        }

        /// <summary>
        ///     Drops keys that lie on the straight line between their neighbours, within a small tolerance.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS DONE BY HAND. Unity's own key reducer is not reachable from an editor script in this
        ///     build - AnimationUtility exposes no SetKeyReduction, and AnimationCurve offers only AddKey,
        ///     RemoveKey, MoveKey and SetKeys. Sampling writes a key on EVERY frame, and for a 1.5 second clip
        ///     that is ~47 keys per curve where the motion may need five. Measured on a single zombie clip
        ///     17,860 keys across 380 curves came to 5.0 MB; removing the redundant ones is the whole game.
        ///
        ///     The first and last keys are always kept, so a clip still starts and ends on its real pose, and
        ///     the tolerance is compared against the curve's own range so a tiny-magnitude channel is not
        ///     reduced more aggressively than a large one.
        /// </remarks>
        private static Keyframe[] ReduceLinear(float[] times, float[] samples)
        {
            var count = times.Length;
            if (count <= 2)
            {
                var shortResult = new Keyframe[count];
                for (var i = 0; i < count; i++) shortResult[i] = new Keyframe(times[i], samples[i]);
                return shortResult;
            }

            var min = float.MaxValue;
            var max = float.MinValue;
            for (var i = 0; i < count; i++)
            {
                if (samples[i] < min) min = samples[i];
                if (samples[i] > max) max = samples[i];
            }

            // Scale the tolerance to the channel's own range, with a floor so a perfectly flat channel still
            // collapses to its two endpoints.
            var range = max - min;
            var tolerance = Mathf.Max(KeyReductionError, range * 0.002f);

            var keep = new bool[count];
            keep[0] = true;
            keep[count - 1] = true;
            ReduceRange(times, samples, 0, count - 1, tolerance, keep);

            var kept = 0;
            for (var i = 0; i < count; i++) if (keep[i]) kept++;

            var result = new Keyframe[kept];
            var index = 0;
            for (var i = 0; i < count; i++)
                if (keep[i]) result[index++] = new Keyframe(times[i], samples[i]);

            return result;
        }

        /// <summary>
        ///     Recursively keeps the midpoint of any span whose deviation from its chord exceeds tolerance.
        /// </summary>
        private static void ReduceRange(float[] times, float[] samples, int first, int last, float tolerance, bool[] keep)
        {
            if (last - first < 2) return;

            var worst = 0f;
            var worstIndex = -1;

            var t0 = times[first];
            var t1 = times[last];
            var span = t1 - t0;
            if (span <= 0f) return;

            for (var i = first + 1; i < last; i++)
            {
                // Value the straight chord predicts at this time.
                var predicted = Mathf.Lerp(samples[first], samples[last], (times[i] - t0) / span);
                var deviation = Mathf.Abs(samples[i] - predicted);
                if (deviation <= worst) continue;
                worst = deviation;
                worstIndex = i;
            }

            if (worstIndex < 0 || worst <= tolerance) return;

            keep[worstIndex] = true;
            ReduceRange(times, samples, first, worstIndex, tolerance, keep);
            ReduceRange(times, samples, worstIndex, last, tolerance, keep);
        }

        /// <summary>
        ///     Builds the binding path for a bone: the chain of names from the Animator's object down to it.
        /// </summary>
        private static string BuildPath(Transform root, Transform target)
        {
            if (target == root) return string.Empty;

            var parts = new List<string>(8);
            var current = target;
            while (current != null && current != root)
            {
                parts.Add(current.name);
                current = current.parent;
            }

            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>The corrected UAL re-exports, searched in this order: UAL2 first, as the per-call scan did.</summary>
        private static readonly string[] UalClipSources =
        {
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_fixed.fbx",
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_fixed.fbx"
        };

        /// <summary>
        ///     Builds the bare-name -> clip index over both UAL re-exports, once per run.
        /// </summary>
        /// <remarks>
        ///     The old lookup walked UAL2 for every manifest entry and UAL1 as well on a miss - up to 112 full
        ///     sub-asset enumerations of two 65 MB FBXs for a 56-entry bake. The semantics are unchanged:
        ///     sources are visited in the same order, and first registration wins, so UAL2 still takes
        ///     precedence over UAL1 and the first clip of a duplicated name still wins.
        /// </remarks>
        private static Dictionary<string, AnimationClip> BuildUalIndex()
        {
            var index = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in UalClipSources)
            {
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (o is not AnimationClip c) continue;
                    if (c.name.StartsWith("__preview__", StringComparison.Ordinal)) continue;
                    var n = c.name;
                    var bar = n.IndexOf('|');
                    if (bar >= 0) n = n.Substring(bar + 1);
                    if (!index.ContainsKey(n)) index[n] = c;
                }
            }

            return index;
        }

        /// <summary>Finds a UAL clip by its bare name in the index built once per run.</summary>
        private static AnimationClip FindUalClip(Dictionary<string, AnimationClip> index, string bareName)
        {
            return index.TryGetValue(bareName, out var clip) ? clip : null;
        }

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
