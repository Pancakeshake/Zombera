using System;
using UnityEngine;

namespace Zombera.Gameplay
{
    /// <summary>
    ///     Project-owned finger grasp pose asset replacing <c>UMA.PoseTools.UMABonePose</c>.
    ///     Stores relative local-rotation deltas per finger bone name.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Data/Hand Grasp Pose", fileName = "HandGraspPose")]
    public sealed class HandGraspPoseAsset : ScriptableObject
    {
        [Serializable]
        public struct BoneRotationEntry
        {
            public string bone;
            public Quaternion rotation;

            public BoneRotationEntry(string boneName, Quaternion localRotationDelta)
            {
                bone = boneName;
                rotation = localRotationDelta;
            }
        }

        [SerializeField] private BoneRotationEntry[] poses = Array.Empty<BoneRotationEntry>();

        public BoneRotationEntry[] Poses => poses;

        public void SetPoses(BoneRotationEntry[] entries)
        {
            poses = entries ?? Array.Empty<BoneRotationEntry>();
        }
    }
}
