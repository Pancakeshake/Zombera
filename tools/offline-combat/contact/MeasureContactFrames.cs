// MeasureContactFrames - bounded Unity editor job for `unity command run_script`.
//
// NOT RUN. It is written for a later run:
//   unity command run_script --project-path A:/Zombera --file tools/offline-combat/contact/MeasureContactFrames.cs --entry MeasureContactFrames.Run
//
// It samples the 16 Humanoid attack clips into A:\Zombera\artifacts\offline-combat\contact\samples.csv.
// The offline analyzer (tools\offline-combat\contact, net10) consumes that CSV; nothing here is needed at runtime.
//
// clip                          style         rig     length (s)   source (animation-timing.md section 1)
// ----------------------------- ------------- ------- ------------ ----------------------------------------
// Armature_Punch_Jab            Jab           Player  0.8667       Attack_Jab
// Armature_Punch_Cross          Cross         Player  1.0000       Attack_Cross
// Armature_Melee_Hook           Hook          Player  0.4667       Attack_Hook
// Armature_Melee_Uppercut       Uppercut      Player  1.0667       Attack_Uppercut
// Armature_Melee_Knee           Knee          Player  0.8667       Attack_Knee
// Armature_Kick                 LowKick       Player  1.1000       Attack_LowKick
// Armature_Melee_Combo          Combo         Player  2.2667       Attack_Combo
// Sword_Light_A                 SwordSlash    Player  0.3667       Attack_SwordSlash (link 0)
// Sword_Light_B                 SwordLightB   Player  0.4333       Attack_Sword_LightB
// Sword_Light_C                 SwordLightC   Player  0.8667       Attack_Sword_LightC
// Sword_Light_D                 SwordLightD   Player  1.6667       Attack_Sword_LightD
// Sword_Heavy_A                 SwordHeavyA   Player  0.7333       Attack_Sword_HeavyA
// Armature_Bow_Shoot            BowShoot      Player  0.6667       BowShoot
// Armature_Bow_Notch            BowNotch      Player  2.5000       BowNotch (draw)
// Zombie_Bite                   ZombieBite    Hazmat  1.5000       Attack
// Zombie_Scratch                ZombieScratch Hazmat  1.8000       AttackAlt
//
// SAMPLING API: PlayableGraph with an AnimationClipPlayable -> AnimationPlayableOutput bound to the rig's
// Animator. Chosen over AnimationClip.SampleAnimation because the clips are 16/16 Humanoid muscle curves:
// the Mecanim playable graph is the path that drives muscles through the Animator's avatar, while
// SampleAnimation is the legacy property-curve sampler whose Humanoid behaviour is not contractual. The
// graph is evaluated manually (DirectorUpdateMode.Manual, playable.SetTime(t), graph.Evaluate(0)), so it
// runs in edit mode in a preview scene with no play mode, no open-scene edits and no scene save.
//
// PLAYER RIG: the brief names Assets/Player.prefab, but that prefab is a DynamicCharacterAvatar whose
// umaData is null (`umaData: {fileID: 0}`, Player.prefab:1384): UMA creates the skeleton through
// EditorApplication.delayCall (DynamicCharacterAvatar.GenerateSingleUMA), so no Hips/Head/hand/foot bones
// exist while a synchronous run_script job samples - and instantiating it queues delay-call work that
// would outlive the preview scene. The serialized player-proportioned Humanoid rig is the baked UMA body
// (same Player_Default controller and avatar family): Assets/00_Inbox/Characters/UmaCivilians/
// Civilian_Baked_20260119.prefab, which carries the full Hips..RightFoot skeleton (prefab line 2488) and
// the Humanoid avatar CivilianAvatar_20260119.asset. Zombie clips use the FBX named in the brief.
//
// BOUNDS: at most 16 clips and 80 frames per clip (1280 sampled frames). A clip whose
// round(length*30)+1 frame count exceeds 80, or a 17th clip, aborts with EXHAUSTED. Nothing is written
// in that case. The caller should expect well under one second for the whole table.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

public static class MeasureContactFrames
{
    private const int MaxClips = 16;
    private const int MaxFramesPerClip = 80;
    private const double Fps = 30.0;

    private const string PlayerRig = "Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab";
    private const string ZombieRig = "Assets/01_Game/04_Zombies/Retopo/Hazmat/Hazmat_Retopo.fbx";

    private static readonly string[] BoneNames =
    {
        "Hips", "Head", "LeftHand", "RightHand", "LeftFoot", "RightFoot"
    };

    private sealed class ClipSpec
    {
        public string Path;
        public string Clip;
        public string Style;
        public string RigPath;
        public float ExpectedLength;
    }

    private sealed class RigInstance
    {
        public GameObject Root;
        public Animator Animator;
        public Transform[] Bones;
    }

    private sealed class BudgetExhaustedException : Exception
    {
        public BudgetExhaustedException(string message) : base(message)
        {
        }
    }

    public static string Run()
    {
        string outputDirectory = ResolveOutputDirectory();
        var metadata = new StringBuilder();
        int clipCount = 0;
        int frameCount = 0;
        int rowCount = 0;
        var csv = new StringBuilder();

        Scene preview = default(Scene);
        var rigs = new Dictionary<string, RigInstance>(StringComparer.Ordinal);
        try
        {
            List<ClipSpec> clips = BuildClipTable();
            if (clips.Count > MaxClips)
            {
                throw new BudgetExhaustedException("clip list has " + clips.Count + " entries, cap is " + MaxClips);
            }

            preview = EditorSceneManager.NewPreviewScene();
            csv.AppendLine("clip,style,frame,time,bone,x,y,z");

            metadata.AppendLine("job=MeasureContactFrames");
            metadata.AppendLine("unity=" + Application.unityVersion);
            metadata.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            metadata.AppendLine("samplingApi=PlayableGraph AnimationClipPlayable -> AnimationPlayableOutput bound to the rig Animator avatar");
            metadata.AppendLine("fps=30");
            metadata.AppendLine("cap=16 clips x 80 frames");
            metadata.AppendLine("rig.player=" + PlayerRig);
            metadata.AppendLine("rig.zombie=" + ZombieRig);

            foreach (var spec in clips)
            {
                AnimationClip clip = LoadClip(spec);
                int lastFrame = ReserveFrames(spec, clip, clipCount, frameCount);
                RigInstance rig = GetRig(rigs, spec.RigPath, preview);

                Vector3 hipsForward;
                SampleClip(clip, spec, rig, lastFrame, csv, ref rowCount, out hipsForward);
                clipCount++;
                frameCount += lastFrame + 1;

                metadata.AppendLine("clip=" + spec.Clip +
                                    "|style=" + spec.Style +
                                    "|rig=" + spec.RigPath +
                                    "|length=" + clip.length.ToString("0.######", CultureInfo.InvariantCulture) +
                                    "|frames=" + (lastFrame + 1).ToString(CultureInfo.InvariantCulture) +
                                    "|hipsForward=" + Format(hipsForward.x) + "," + Format(hipsForward.y) + "," +
                                    Format(hipsForward.z));
            }
        }
        catch (BudgetExhaustedException exception)
        {
            return "MeasureContactFrames EXHAUSTED: " + exception.Message +
                   " (hard cap: 16 clips x 80 frames; nothing written)";
        }
        catch (Exception exception)
        {
            return "MeasureContactFrames ERROR: " + exception.GetType().Name + ": " + exception.Message;
        }
        finally
        {
            ReleaseRigs(rigs);
            if (preview.IsValid() && preview.isLoaded)
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        try
        {
            Directory.CreateDirectory(outputDirectory);
            string samplesPath = Path.Combine(outputDirectory, "samples.csv");
            string metaPath = Path.Combine(outputDirectory, "samples-meta.txt");

            metadata.AppendLine("clips=" + clipCount.ToString(CultureInfo.InvariantCulture));
            metadata.AppendLine("frames=" + frameCount.ToString(CultureInfo.InvariantCulture));
            metadata.AppendLine("rows=" + rowCount.ToString(CultureInfo.InvariantCulture));
            metadata.AppendLine("status=OK");

            File.WriteAllText(samplesPath, csv.ToString(), new UTF8Encoding(false));
            File.WriteAllText(metaPath, metadata.ToString(), new UTF8Encoding(false));

            return "MeasureContactFrames OK clips=" + clipCount + " frames=" + frameCount + " rows=" + rowCount +
                   " -> " + samplesPath;
        }
        catch (Exception exception)
        {
            return "MeasureContactFrames ERROR writing output: " + exception.GetType().Name + ": " + exception.Message;
        }
    }

    private static AnimationClip LoadClip(ClipSpec spec)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(spec.Path);
        if (clip == null)
        {
            throw new InvalidOperationException("clip not found: " + spec.Path);
        }
        if (Mathf.Abs(clip.length - spec.ExpectedLength) > 0.02f)
        {
            throw new InvalidOperationException("clip length changed: " + spec.Clip + " is " +
                                                clip.length.ToString("0.####", CultureInfo.InvariantCulture) +
                                                "s, expected " +
                                                spec.ExpectedLength.ToString("0.####", CultureInfo.InvariantCulture));
        }
        return clip;
    }

    private static int ReserveFrames(ClipSpec spec, AnimationClip clip, int clipCount, int frameCount)
    {
        if (clipCount >= MaxClips)
        {
            throw new BudgetExhaustedException("clip budget reached at " + spec.Clip);
        }

        int lastFrame = Mathf.RoundToInt(clip.length * (float)Fps);
        int framesThisClip = lastFrame + 1;
        if (framesThisClip > MaxFramesPerClip)
        {
            throw new BudgetExhaustedException(spec.Clip + " needs " + framesThisClip +
                                               " frames, per-clip cap is " + MaxFramesPerClip);
        }
        if (frameCount + framesThisClip > MaxClips * MaxFramesPerClip)
        {
            throw new BudgetExhaustedException("total frame cap reached at " + spec.Clip);
        }
        return lastFrame;
    }

    private static RigInstance GetRig(Dictionary<string, RigInstance> rigs, string path, Scene preview)
    {
        RigInstance rig;
        if (rigs.TryGetValue(path, out rig)) return rig;
        rig = CreateRig(path, preview);
        rigs.Add(path, rig);
        return rig;
    }

    private static void ReleaseRigs(Dictionary<string, RigInstance> rigs)
    {
        foreach (var pair in rigs)
        {
            DestroyRig(pair.Value);
        }
    }

    private static void SampleClip(AnimationClip clip, ClipSpec spec, RigInstance rig, int lastFrame,
        StringBuilder csv, ref int rowCount, out Vector3 hipsForward)
    {
        PlayableGraph graph = PlayableGraph.Create("MeasureContactFrames");
        hipsForward = Vector3.forward;
        try
        {
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "contact-frames", rig.Animator);
            AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            output.SetSourcePlayable(playable);
            graph.Play();

            for (int frame = 0; frame <= lastFrame; frame++)
            {
                double time = frame / Fps;
                playable.SetTime(time);
                graph.Evaluate(0f);

                if (frame == 0)
                {
                    hipsForward = rig.Bones[0].forward;
                    AppendRow(csv, spec, 0, time, "HipsForward", hipsForward);
                    rowCount++;
                }

                for (int bone = 0; bone < BoneNames.Length; bone++)
                {
                    AppendRow(csv, spec, frame, time, BoneNames[bone], rig.Bones[bone].position);
                    rowCount++;
                }
            }
        }
        finally
        {
            if (graph.IsValid()) graph.Destroy();
        }
    }

    private static void AppendRow(StringBuilder csv, ClipSpec spec, int frame, double time, string bone, Vector3 value)
    {
        csv.Append(spec.Clip).Append(',')
            .Append(spec.Style).Append(',')
            .Append(frame.ToString(CultureInfo.InvariantCulture)).Append(',')
            .Append(time.ToString("0.######", CultureInfo.InvariantCulture)).Append(',')
            .Append(bone).Append(',')
            .Append(Format(value.x)).Append(',')
            .Append(Format(value.y)).Append(',')
            .Append(Format(value.z)).AppendLine();
    }

    private static string Format(float value)
    {
        return value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static RigInstance CreateRig(string path, Scene preview)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) throw new InvalidOperationException("rig not found: " + path);

        GameObject root = PrefabUtility.InstantiatePrefab(prefab, preview) as GameObject;
        if (root == null)
        {
            root = UnityEngine.Object.Instantiate(prefab);
            EditorSceneManager.MoveGameObjectToScene(root, preview);
        }

        root.transform.position = Vector3.zero;
        root.transform.rotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;

        Animator animator = root.GetComponent<Animator>();
        if (animator == null) animator = root.GetComponentInChildren<Animator>(true);
        if (animator == null) throw new InvalidOperationException("rig has no Animator: " + path);
        if (animator.avatar == null || !animator.avatar.isHuman)
        {
            throw new InvalidOperationException("rig Animator avatar is not Humanoid: " + path);
        }

        animator.enabled = true;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        var bones = new Transform[BoneNames.Length];
        bones[0] = animator.GetBoneTransform(HumanBodyBones.Hips);
        bones[1] = animator.GetBoneTransform(HumanBodyBones.Head);
        bones[2] = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        bones[3] = animator.GetBoneTransform(HumanBodyBones.RightHand);
        bones[4] = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        bones[5] = animator.GetBoneTransform(HumanBodyBones.RightFoot);
        for (int index = 0; index < bones.Length; index++)
        {
            if (bones[index] == null)
            {
                throw new InvalidOperationException("rig is missing Humanoid bone " + BoneNames[index] + ": " + path);
            }
        }

        return new RigInstance { Root = root, Animator = animator, Bones = bones };
    }

    private static void DestroyRig(RigInstance rig)
    {
        if (rig == null) return;
        if (rig.Root != null) UnityEngine.Object.DestroyImmediate(rig.Root);
        rig.Root = null;
        rig.Animator = null;
        rig.Bones = null;
    }

    private static string ResolveOutputDirectory()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        return Path.Combine(projectRoot, "artifacts", "offline-combat", "contact");
    }

    private static List<ClipSpec> BuildClipTable()
    {
        var clips = new List<ClipSpec>(MaxClips);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Punch_Jab.anim", "Jab", PlayerRig, 0.86666673f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Punch_Cross.anim", "Cross", PlayerRig, 1f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Hook.anim", "Hook", PlayerRig, 0.4666667f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Uppercut.anim", "Uppercut", PlayerRig, 1.0666667f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Knee.anim", "Knee", PlayerRig, 0.86666673f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Kick.anim", "LowKick", PlayerRig, 1.1f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Combo.anim", "Combo", PlayerRig, 2.266667f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_A.anim", "SwordSlash", PlayerRig, 0.36666667f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_B.anim", "SwordLightB", PlayerRig, 0.43333337f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_C.anim", "SwordLightC", PlayerRig, 0.86666673f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_D.anim", "SwordLightD", PlayerRig, 1.6666667f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Heavy_A.anim", "SwordHeavyA", PlayerRig, 0.73333335f);
        Add(clips, "Assets/02_Shared/Animations/Players/Bow/Armature_Bow_Shoot.anim", "BowShoot", PlayerRig, 0.6666667f);
        Add(clips, "Assets/02_Shared/Animations/Players/Bow/Armature_Bow_Notch.anim", "BowNotch", PlayerRig, 2.5000002f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Zombie_Bite.anim", "ZombieBite", ZombieRig, 1.5000001f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Zombie_Scratch.anim", "ZombieScratch", ZombieRig, 1.8000001f);
        return clips;
    }

    private static void Add(List<ClipSpec> clips, string path, string style, string rig, float expectedLength)
    {
        clips.Add(new ClipSpec
        {
            Path = path,
            Clip = Path.GetFileNameWithoutExtension(path),
            Style = style,
            RigPath = rig,
            ExpectedLength = expectedLength
        });
    }
}
