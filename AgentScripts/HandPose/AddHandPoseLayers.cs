// run_script entry point:
//   unity command run_script --file AgentScripts/HandPose/AddHandPoseLayers.cs --entry AddHandPoseLayers.Run
//   unity command run_script --file AgentScripts/HandPose/AddHandPoseLayers.cs --entry AddHandPoseLayers.Report
// Run rebuilds the two finger-only layers on the three Humanoid gameplay controllers. It saves ONLY each
// controller it changed with AssetDatabase.SaveAssetIfDirty; it never calls AssetDatabase.SaveAssets().
// Fist/Grip/TriggerGrip/SupportGrip use the local, untracked Kevin Iglesias "Human Animations" import
// (Masked Poses FBX sub-clips). A clean checkout without that pack stays compilable because the pack is
// referenced only by path strings; the builder falls back to our generated HandPose_<Name>.anim for a
// missing pack clip and prints "FALLBACK <pose> <path>" in the report.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Zombera.Characters.Animation.HandPose;

public static class AddHandPoseLayers
{
    private const string HandsFolder = "Assets/02_Shared/Animations/Poses/Hands";
    private const string KevinMaskedPoses =
        "Assets/Kevin Iglesias/Human Animations/Animations/Masked Poses";
    private const string PackFistPath = KevinMaskedPoses + "/Human@HandsClosed01.fbx";
    private const string PackGripPath = KevinMaskedPoses + "/Human@ObjectGripHands01.fbx";
    private const string PackRifleHoldPath = KevinMaskedPoses + "/HumanM@WeaponHold_Rifle01.fbx";
    private const string LeftLayerName = "HandPose L";
    private const string RightLayerName = "HandPose R";
    private const string LeftMaskPath = HandsFolder + "/HandMask_LeftFingers.mask";
    private const string RightMaskPath = HandsFolder + "/HandMask_RightFingers.mask";
    private const string PlayerController = "Assets/02_Shared/Animations/Players/Player_Default.controller";
    private const string CivilianController = "Assets/02_Shared/Animations/Civilians/Civilian_Locomotion.controller";
    private const string TrafficController = "Assets/02_Shared/Animations/Civilians/Traffic_Rider.controller";

    private sealed class ControllerSpec
    {
        public string Path;
        public HandPoseId DefaultPose;
        public bool AddBootstrap;
    }

    private sealed class PoseSpec
    {
        public HandPoseId Pose;
        public string PackPath;
        public string PackClipName;
    }

    private sealed class ResolvedClip
    {
        public HandPoseId Pose;
        public AnimationClip Clip;
        public string Path;
        public string ClipName;
        public string Source;
        public bool HumanMotion;
        public bool Fallback;
    }

    private static readonly ControllerSpec[] Controllers =
    {
        new() { Path = PlayerController, DefaultPose = HandPoseId.Relaxed, AddBootstrap = true },
        new() { Path = CivilianController, DefaultPose = HandPoseId.Relaxed, AddBootstrap = false },
        new() { Path = TrafficController, DefaultPose = HandPoseId.Grip, AddBootstrap = false }
    };

    // Pack sub-clip names were read from each FBX's .meta clipAnimations; they happen to equal the file
    // stems here. HumanM@WeaponHold_Rifle01 left index curls 62.6 deg (support) and right 44.4 (trigger),
    // so the same clip serves both TriggerGrip (right layer) and SupportGrip (left layer).
    private static readonly PoseSpec[] PoseSpecs =
    {
        new() { Pose = HandPoseId.Relaxed },
        new() { Pose = HandPoseId.Fist, PackPath = PackFistPath, PackClipName = "Human@HandsClosed01" },
        new() { Pose = HandPoseId.Grip, PackPath = PackGripPath, PackClipName = "Human@ObjectGripHands01" },
        new()
        {
            Pose = HandPoseId.TriggerGrip, PackPath = PackRifleHoldPath,
            PackClipName = "HumanM@WeaponHold_Rifle01"
        },
        new()
        {
            Pose = HandPoseId.SupportGrip, PackPath = PackRifleHoldPath,
            PackClipName = "HumanM@WeaponHold_Rifle01"
        },
        new() { Pose = HandPoseId.Reins },
        new() { Pose = HandPoseId.Open },
        new() { Pose = HandPoseId.Point }
    };

    public static string Run()
    {
        var masks = ResolveMasks();
        var clips = ResolveClips();
        var report = new StringBuilder();
        AppendClipReport(report, clips);
        foreach (var spec in Controllers)
        {
            AppendController(report, spec, masks, clips, true);
        }

        var text = report.ToString();
        Debug.Log(text);
        return text;
    }

    public static string Report()
    {
        var masks = ResolveMasks();
        var clips = ResolveClips();
        var report = new StringBuilder();
        AppendClipReport(report, clips);
        foreach (var spec in Controllers)
        {
            AppendController(report, spec, masks, clips, false);
        }

        var text = report.ToString();
        Debug.Log(text);
        return text;
    }

    private static void AppendClipReport(StringBuilder report, ResolvedClip[] clips)
    {
        for (var i = 0; i < clips.Length; i++)
        {
            var item = clips[i];
            if (item.Fallback)
            {
                report.AppendLine($"FALLBACK {item.Pose} {item.Path}");
            }

            if (item.Clip == null)
            {
                report.AppendLine($"[AddHandPoseLayers] CLIP {item.Pose} MISSING path={item.Path}");
                continue;
            }

            report.AppendLine(
                $"[AddHandPoseLayers] CLIP {item.Pose} path='{item.Path}' clip='{item.ClipName}' " +
                $"humanMotion={item.HumanMotion} source={item.Source}");
        }
    }

    private static void AppendController(
        StringBuilder report,
        ControllerSpec spec,
        AvatarMask[] masks,
        ResolvedClip[] clips,
        bool apply)
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(spec.Path);
        if (controller == null)
        {
            report.AppendLine($"[AddHandPoseLayers] MISSING controller {spec.Path}");
            return;
        }

        if (masks[0] == null || masks[1] == null || HasMissingClip(clips))
        {
            report.AppendLine($"[AddHandPoseLayers] {spec.Path}: masks or pose clips missing; skipped");
            return;
        }

        var before = controller.layers.Length;
        if (!apply)
        {
            report.AppendLine(
                $"[AddHandPoseLayers] DRY {spec.Path}: layers={before} states={StateList()} " +
                $"default={spec.DefaultPose} maskL={LeftMaskPath} maskR={RightMaskPath}");
            return;
        }

        RemoveExistingLayers(controller);
        BuildLayer(controller, LeftLayerName, masks[0], spec.DefaultPose, clips, false);
        BuildLayer(controller, RightLayerName, masks[1], spec.DefaultPose, clips, spec.AddBootstrap);
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssetIfDirty(controller);
        report.AppendLine(
            $"[AddHandPoseLayers] {spec.Path}: layers {before}->{controller.layers.Length}; " +
            $"states={StateList()}; default={spec.DefaultPose}; maskL={LeftMaskPath}; maskR={RightMaskPath}; " +
            $"bootstrap={(spec.AddBootstrap ? "HandPose R" : "none")}");
    }

    private static void RemoveExistingLayers(AnimatorController controller)
    {
        var layers = controller.layers;
        for (var i = layers.Length - 1; i >= 0; i--)
        {
            if (layers[i].name == LeftLayerName || layers[i].name == RightLayerName)
            {
                controller.RemoveLayer(i);
            }
        }
    }

    private static void BuildLayer(
        AnimatorController controller,
        string layerName,
        AvatarMask mask,
        HandPoseId defaultPose,
        ResolvedClip[] clips,
        bool addBootstrap)
    {
        controller.AddLayer(layerName);
        var index = controller.layers.Length - 1;
        var layers = controller.layers;
        var layer = layers[index];
        layer.avatarMask = mask;
        layer.defaultWeight = 1f;
        layer.blendingMode = AnimatorLayerBlendingMode.Override;
        layer.iKPass = false;
        layers[index] = layer;
        controller.layers = layers;

        var machine = controller.layers[index].stateMachine;
        AnimatorState defaultState = null;
        for (var pose = (int)HandPoseId.Relaxed; pose <= (int)HandPoseId.Point; pose++)
        {
            var id = (HandPoseId)pose;
            var state = machine.AddState(id.ToString());
            state.motion = clips[pose - 1].Clip;
            state.writeDefaultValues = true;
            state.speed = 1f;
            if (id == defaultPose)
            {
                defaultState = state;
            }
        }

        machine.defaultState = defaultState;
        if (addBootstrap)
        {
            machine.AddStateMachineBehaviour(typeof(HandPoseLayerBootstrap));
        }
    }

    private static AvatarMask[] ResolveMasks()
    {
        return new[]
        {
            AssetDatabase.LoadAssetAtPath<AvatarMask>(LeftMaskPath),
            AssetDatabase.LoadAssetAtPath<AvatarMask>(RightMaskPath)
        };
    }

    private static ResolvedClip[] ResolveClips()
    {
        var resolved = new ResolvedClip[PoseSpecs.Length];
        for (var i = 0; i < PoseSpecs.Length; i++)
        {
            var spec = PoseSpecs[i];
            var generatedPath = $"{HandsFolder}/HandPose_{spec.Pose}.anim";
            var generated = AssetDatabase.LoadAssetAtPath<AnimationClip>(generatedPath);
            var item = new ResolvedClip
            {
                Pose = spec.Pose,
                Clip = generated,
                Path = generatedPath,
                ClipName = generated != null ? generated.name : spec.Pose.ToString(),
                Source = "generated",
                HumanMotion = generated != null && generated.isHumanMotion
            };

            if (!string.IsNullOrEmpty(spec.PackPath))
            {
                var packClip = LoadPackClip(spec.PackPath, spec.PackClipName);
                if (packClip != null)
                {
                    item.Clip = packClip;
                    item.Path = spec.PackPath;
                    item.ClipName = packClip.name;
                    item.Source = "pack";
                    item.HumanMotion = packClip.isHumanMotion;
                }
                else if (item.Clip != null)
                {
                    item.Source = "fallback";
                    item.Fallback = true;
                }
            }

            if (item.Clip == null)
            {
                item.Source = "missing";
            }

            resolved[i] = item;
        }

        return resolved;
    }

    private static AnimationClip LoadPackClip(string path, string clipName)
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath(path);
        if (assets == null)
        {
            return null;
        }

        for (var i = 0; i < assets.Length; i++)
        {
            if (!(assets[i] is AnimationClip clip))
            {
                continue;
            }

            if (clip.name.StartsWith("__preview__", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(clip.name, clipName, StringComparison.Ordinal))
            {
                return clip;
            }
        }

        return null;
    }

    private static bool HasMissingClip(ResolvedClip[] clips)
    {
        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i].Clip == null)
            {
                return true;
            }
        }

        return false;
    }

    private static string StateList()
    {
        var names = new List<string>((int)HandPoseId.Point);
        for (var pose = (int)HandPoseId.Relaxed; pose <= (int)HandPoseId.Point; pose++)
        {
            names.Add(((HandPoseId)pose).ToString());
        }

        return string.Join(",", names);
    }
}
