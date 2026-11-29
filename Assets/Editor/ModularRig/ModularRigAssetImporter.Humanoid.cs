// ModularRigAssetImporter.Humanoid.cs
// Explicit UMA-to-Unity Humanoid Avatar mapping and canonical T-pose enforcement for Mecanim retargeting.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.ModularRig
{
    public static partial class ModularRigAssetImporter
    {
        private static readonly (string HumanName, string BoneName)[] UmaHumanoidMap =
        {
            ("Hips", "Hips"),
            ("Spine", "LowerBack"),
            ("Chest", "Spine"),
            ("UpperChest", "Spine1"),
            ("Neck", "Neck"),
            ("Head", "Head"),
            ("LeftShoulder", "LeftShoulder"),
            ("LeftUpperArm", "LeftArm"),
            ("LeftLowerArm", "LeftForeArm"),
            ("LeftHand", "LeftHand"),
            ("RightShoulder", "RightShoulder"),
            ("RightUpperArm", "RightArm"),
            ("RightLowerArm", "RightForeArm"),
            ("RightHand", "RightHand"),
            ("LeftUpperLeg", "LeftUpLeg"),
            ("LeftLowerLeg", "LeftLeg"),
            ("LeftFoot", "LeftFoot"),
            ("LeftToes", "LeftToeBase"),
            ("RightUpperLeg", "RightUpLeg"),
            ("RightLowerLeg", "RightLeg"),
            ("RightFoot", "RightFoot"),
            ("RightToes", "RightToeBase"),
            ("Left Thumb Proximal", "LeftHandFinger01_01"),
            ("Left Thumb Intermediate", "LeftHandFinger01_02"),
            ("Left Thumb Distal", "LeftHandFinger01_03"),
            ("Left Index Proximal", "LeftHandFinger02_01"),
            ("Left Index Intermediate", "LeftHandFinger02_02"),
            ("Left Index Distal", "LeftHandFinger02_03"),
            ("Left Middle Proximal", "LeftHandFinger03_01"),
            ("Left Middle Intermediate", "LeftHandFinger03_02"),
            ("Left Middle Distal", "LeftHandFinger03_03"),
            ("Left Ring Proximal", "LeftHandFinger04_01"),
            ("Left Ring Intermediate", "LeftHandFinger04_02"),
            ("Left Ring Distal", "LeftHandFinger04_03"),
            ("Left Little Proximal", "LeftHandFinger05_01"),
            ("Left Little Intermediate", "LeftHandFinger05_02"),
            ("Left Little Distal", "LeftHandFinger05_03"),
            ("Right Thumb Proximal", "RightHandFinger01_01"),
            ("Right Thumb Intermediate", "RightHandFinger01_02"),
            ("Right Thumb Distal", "RightHandFinger01_03"),
            ("Right Index Proximal", "RightHandFinger02_01"),
            ("Right Index Intermediate", "RightHandFinger02_02"),
            ("Right Index Distal", "RightHandFinger02_03"),
            ("Right Middle Proximal", "RightHandFinger03_01"),
            ("Right Middle Intermediate", "RightHandFinger03_02"),
            ("Right Middle Distal", "RightHandFinger03_03"),
            ("Right Ring Proximal", "RightHandFinger04_01"),
            ("Right Ring Intermediate", "RightHandFinger04_02"),
            ("Right Ring Distal", "RightHandFinger04_03"),
            ("Right Little Proximal", "RightHandFinger05_01"),
            ("Right Little Intermediate", "RightHandFinger05_02"),
            ("Right Little Distal", "RightHandFinger05_03")
        };

        private static void ConfigureBaseBodyFbx(string path)
        {
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) throw new FileNotFoundException("Base FBX missing", path);

            // Pass 1: import Generic so we can read exact Transform rest positions/rotations/scales.
            imp.animationType = ModelImporterAnimationType.Generic;
            imp.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            imp.importAnimation = false;
            imp.importBlendShapes = true;
            imp.importBlendShapeNormals = ModelImporterNormals.Import;
            imp.materialImportMode = ModelImporterMaterialImportMode.None;
            imp.isReadable = false;
            imp.SaveAndReimport();

            var fbxRoot = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (fbxRoot == null) throw new FileNotFoundException("Base FBX failed to load", path);

            // Enforce canonical Unity T-pose on a temporary clone when sampling HumanDescription.skeleton
            // so Mecanim solves arms/legs/feet from a true T-pose without altering the FBX bindpose.
            var skeleton = new List<SkeletonBone>(180);
            var available = new HashSet<string>(StringComparer.Ordinal);
            var poseProbe = UnityEngine.Object.Instantiate(fbxRoot);
            try
            {
                poseProbe.name = fbxRoot.name;
                EnforceCanonicalTPose(poseProbe.transform);
                CollectSkeletonFromHierarchy(poseProbe.transform, skeleton, available);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(poseProbe);
            }

            var mapped = new List<HumanBone>(UmaHumanoidMap.Length);
            for (var i = 0; i < UmaHumanoidMap.Length; i++)
            {
                var pair = UmaHumanoidMap[i];
                if (!available.Contains(pair.BoneName)) continue;

                mapped.Add(new HumanBone
                {
                    humanName = pair.HumanName,
                    boneName = pair.BoneName,
                    limit = new HumanLimit { useDefaultValues = true }
                });
            }

            // Pass 2: build clean Humanoid Avatar with exact T-pose SkeletonBone transforms.
            imp.animationType = ModelImporterAnimationType.Human;
            imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            imp.humanDescription = new HumanDescription
            {
                human = mapped.ToArray(),
                skeleton = skeleton.ToArray(),
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                armStretch = 0.05f,
                legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false
            };
            imp.SaveAndReimport();

            var avatar = LoadAvatarFromFbx(path);
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
                Debug.LogWarning($"[ModularRigAssetImporter] Humanoid Avatar validation warning on '{path}'.");
        }

        private static void EnforceCanonicalTPose(Transform root)
        {
            var leftFoot = FindTransformRecursive(root, "LeftFoot");
            var footRestY = leftFoot != null ? leftFoot.position.y : 0.10f;

            // Unity left-handed character space (+Z forward, +Y up): Left is -X, Right is +X.
            AlignBoneChainToDirection(root, "LeftArm", "LeftForeArm", Vector3.left);
            AlignBoneChainToDirection(root, "LeftForeArm", "LeftHand", Vector3.left);
            AlignBoneChainToDirection(root, "RightArm", "RightForeArm", Vector3.right);
            AlignBoneChainToDirection(root, "RightForeArm", "RightHand", Vector3.right);

            AlignBoneChainToDirection(root, "LeftUpLeg", "LeftLeg", Vector3.down);
            AlignBoneChainToDirection(root, "LeftLeg", "LeftFoot", Vector3.down);
            AlignBoneChainToDirection(root, "RightUpLeg", "RightLeg", Vector3.down);
            AlignBoneChainToDirection(root, "RightLeg", "RightFoot", Vector3.down);

            AlignBoneChainToDirection(root, "LeftFoot", "LeftToeBase", Vector3.forward);
            AlignBoneChainToDirection(root, "RightFoot", "RightToeBase", Vector3.forward);

            // Preserve sole-to-floor clearance after straightening splayed A-pose legs.
            var hips = FindTransformRecursive(root, "Hips");
            if (hips != null && leftFoot != null)
            {
                var dy = footRestY - leftFoot.position.y;
                if (Mathf.Abs(dy) > 1e-4f)
                    hips.position += new Vector3(0f, dy, 0f);
            }
        }

        private static void AlignBoneChainToDirection(
            Transform root,
            string boneName,
            string childName,
            Vector3 desiredWorldDir)
        {
            var bone = FindTransformRecursive(root, boneName);
            var child = FindTransformRecursive(root, childName);
            if (bone == null || child == null) return;

            var currentDir = (child.position - bone.position).normalized;
            if (currentDir.sqrMagnitude < 1e-6f) return;

            var delta = Quaternion.FromToRotation(currentDir, desiredWorldDir.normalized);
            bone.rotation = delta * bone.rotation;
        }

        private static void CollectSkeletonFromHierarchy(
            Transform current,
            List<SkeletonBone> skeleton,
            HashSet<string> names)
        {
            skeleton.Add(new SkeletonBone
            {
                name = current.name,
                position = current.localPosition,
                rotation = current.localRotation,
                scale = current.localScale
            });
            names.Add(current.name);

            for (var i = 0; i < current.childCount; i++)
                CollectSkeletonFromHierarchy(current.GetChild(i), skeleton, names);
        }
    }
}
