// WeaponGraspPoseSyncTool.cs — Editor tool syncing validated m1-round-51 Pistol trigger-finger
// and Polearm lead/rear hand grasp pose deltas into HandGraspPoseAsset + WeaponGripCatalog.asset.
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Gameplay;

namespace Zombera.Editor.Combat
{
    /// <summary>
    ///     Syncs the Combat Arena m1-round-51 validated finger grasp specs (PISTOL_GRIP_SPEC trigger-finger
    ///     inside guard + POLE_LEAD_CURL_SPEC forward-hand wrap + POLE_REAR_CURL_SPEC rear-hand wrap)
    ///     into project-owned <see cref="HandGraspPoseAsset"/> resources and <see cref="WeaponGripCatalog"/>.
    /// </summary>
    public static class WeaponGraspPoseSyncTool
    {
        public const string GraspFolderAssetPath = "Assets/01_Game/05_Combat/Resources/HandGraspPoses";
        public const string CatalogAssetPath = "Assets/01_Game/05_Combat/Resources/WeaponGripCatalog.asset";
        public const string PistolRightAssetPath = GraspFolderAssetPath + "/Grasp_Pistol_Right.asset";
        public const string PolearmRightAssetPath = GraspFolderAssetPath + "/Grasp_Polearm_Right.asset";
        public const string PolearmLeftAssetPath = GraspFolderAssetPath + "/Grasp_Polearm_Left.asset";

        private readonly struct FingerCurlSpec
        {
            public readonly string Prefix;
            public readonly Vector3 Axis;
            public readonly float Phalanx1Rad;
            public readonly float Phalanx2Rad;
            public readonly float Phalanx3Rad;

            public FingerCurlSpec(string prefix, Vector3 axis, float a1, float a2, float a3)
            {
                Prefix = prefix;
                Axis = axis.normalized;
                Phalanx1Rad = a1;
                Phalanx2Rad = a2;
                Phalanx3Rad = a3;
            }
        }

        // Exact m1-round-51 PISTOL_GRIP_SPEC (combat-shield-rig.js:55-61):
        // Pinky closes flush around lower grip; Ring/Middle snug against backstrap;
        // Index extends straight forward and curls fingertip inside trigger guard onto trigger blade;
        // Thumb rests cleanly along the left frame side.
        private static readonly FingerCurlSpec[] PistolRightSpecs =
        {
            new("RightHandFinger01", Vector3.right, 0.84f, 0.84f, 1.08f),
            new("RightHandFinger02", Vector3.right, 0.12f, 0.08f, 0.06f),
            new("RightHandFinger03", Vector3.right, 0.14f, 0.08f, 0.06f),
            new("RightHandFinger04", Vector3.right, -2.05f, -0.82f, 0.12f),
            new("RightHandFinger05", Vector3.left, 0.48f, 0.56f, 0.42f)
        };

        // Exact m1-round-51 POLE_REAR_CURL_SPEC (combat-shield-rig.js:35-41):
        // Rear right-hand shaft-wrapping fist curl around 2.4 cm wooden polearm shaft.
        private static readonly FingerCurlSpec[] PolearmRearRightSpecs =
        {
            new("RightHandFinger01", Vector3.right, 0.48f, 1.14f, 1.14f),
            new("RightHandFinger02", Vector3.right, 0.28f, 0.72f, 0.72f),
            new("RightHandFinger03", Vector3.right, 0.16f, 0.55f, 0.55f),
            new("RightHandFinger04", Vector3.right, 0.32f, 0.55f, 0.48f),
            new("RightHandFinger05", Vector3.left, 0.48f, 0.62f, 0.48f)
        };

        // Exact m1-round-51 POLE_LEAD_CURL_SPEC (combat-shield-rig.js:44-50):
        // Forward lead left-hand shaft-wrapping fist curl around 2.4 cm wooden polearm shaft.
        private static readonly FingerCurlSpec[] PolearmLeadLeftSpecs =
        {
            new("LeftHandFinger01", Vector3.right, 0.50f, 1.22f, 1.22f),
            new("LeftHandFinger02", Vector3.right, 0.16f, 0.22f, 0.22f),
            new("LeftHandFinger03", Vector3.right, 0.14f, 0.34f, 0.34f),
            new("LeftHandFinger04", Vector3.right, 0.54f, 1.28f, 1.20f),
            new("LeftHandFinger05", Vector3.left, 0.46f, 0.56f, 0.46f)
        };

        [MenuItem("Tools/Zombera/Combat/Sync Validated Pistol & Polearm Grasp Poses")]
        public static void SyncValidatedGraspPoses()
        {
            EnsureAssetFolder(GraspFolderAssetPath);

            var pistolRight = LoadOrCreatePoseAsset(PistolRightAssetPath, BuildPistolRightEntries());
            var polearmRight = LoadOrCreatePoseAsset(PolearmRightAssetPath, BuildPolearmRightEntries());
            var polearmLeft = LoadOrCreatePoseAsset(PolearmLeftAssetPath, BuildPolearmLeftEntries());

            var catalog = AssetDatabase.LoadAssetAtPath<WeaponGripCatalog>(CatalogAssetPath);
            if (catalog == null)
            {
                Debug.LogWarning($"[WeaponGraspPoseSyncTool] Catalog not found at {CatalogAssetPath}; grasp assets saved without catalog wiring.");
                AssetDatabase.SaveAssets();
                return;
            }

            ApplyValidatedOverridesToCatalog(catalog, pistolRight, polearmRight, polearmLeft);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[WeaponGraspPoseSyncTool] Synced validated Pistol trigger-finger and Polearm lead/rear grasp poses into WeaponGripCatalog.");
        }

        /// <summary>Builds the 15-bone m1-round-51 Pistol right-hand grasp pose entries.</summary>
        public static HandGraspPoseAsset.BoneRotationEntry[] BuildPistolRightEntries()
        {
            return BuildEntriesFromSpecs(PistolRightSpecs);
        }

        /// <summary>Builds the 15-bone m1-round-51 Polearm rear right-hand grasp pose entries.</summary>
        public static HandGraspPoseAsset.BoneRotationEntry[] BuildPolearmRightEntries()
        {
            return BuildEntriesFromSpecs(PolearmRearRightSpecs);
        }

        /// <summary>Builds the 15-bone m1-round-51 Polearm forward lead left-hand grasp pose entries.</summary>
        public static HandGraspPoseAsset.BoneRotationEntry[] BuildPolearmLeftEntries()
        {
            return BuildEntriesFromSpecs(PolearmLeadLeftSpecs);
        }

        /// <summary>Wires Pistol and Polearm grasp pose overrides into <paramref name="catalog"/> non-destructively.</summary>
        public static void ApplyValidatedOverridesToCatalog(
            WeaponGripCatalog catalog,
            HandGraspPoseAsset pistolRight,
            HandGraspPoseAsset polearmRight,
            HandGraspPoseAsset polearmLeft)
        {
            if (catalog == null) return;

            catalog.SetStyleGraspOverride(new WeaponGripCatalog.StyleGraspOverride
            {
                holdStyle = WeaponGripCatalog.GripHoldStyle.Pistol,
                maleRight = pistolRight,
                maleLeft = null,
                femaleRight = pistolRight,
                femaleLeft = null
            });

            catalog.SetStyleGraspOverride(new WeaponGripCatalog.StyleGraspOverride
            {
                holdStyle = WeaponGripCatalog.GripHoldStyle.Polearm,
                maleRight = polearmRight,
                maleLeft = polearmLeft,
                femaleRight = polearmRight,
                femaleLeft = polearmLeft
            });
        }

        private static HandGraspPoseAsset.BoneRotationEntry[] BuildEntriesFromSpecs(FingerCurlSpec[] specs)
        {
            var entries = new HandGraspPoseAsset.BoneRotationEntry[specs.Length * 3];
            var cursor = 0;

            for (var i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                entries[cursor++] = MakeEntry(spec.Prefix + "_01", spec.Axis, spec.Phalanx1Rad);
                entries[cursor++] = MakeEntry(spec.Prefix + "_02", spec.Axis, spec.Phalanx2Rad);
                entries[cursor++] = MakeEntry(spec.Prefix + "_03", spec.Axis, spec.Phalanx3Rad);
            }

            return entries;
        }

        private static HandGraspPoseAsset.BoneRotationEntry MakeEntry(string boneName, Vector3 axis, float radians)
        {
            var half = radians * 0.5f;
            var sin = Mathf.Sin(half);
            var cos = Mathf.Cos(half);
            var rot = new Quaternion(axis.x * sin, axis.y * sin, axis.z * sin, cos);
            return new HandGraspPoseAsset.BoneRotationEntry(boneName, rot);
        }

        private static HandGraspPoseAsset LoadOrCreatePoseAsset(
            string assetPath,
            HandGraspPoseAsset.BoneRotationEntry[] entries)
        {
            var asset = AssetDatabase.LoadAssetAtPath<HandGraspPoseAsset>(assetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<HandGraspPoseAsset>();
                asset.SetPoses(entries);
                AssetDatabase.CreateAsset(asset, assetPath);
                return asset;
            }

            asset.SetPoses(entries);
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void EnsureAssetFolder(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;

            var parent = Path.GetDirectoryName(assetFolderPath)?.Replace('\\', '/');
            var name = Path.GetFileName(assetFolderPath);
            if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(name))
            {
                if (!AssetDatabase.IsValidFolder(parent)) EnsureAssetFolder(parent);
                AssetDatabase.CreateFolder(parent, name);
            }
        }
    }
}
