#region

using System;
using UnityEngine;
using Zombera.Inventory;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Named-bone socket fallback for a humanoid rig. Split out of <c>WeaponSystem.Visuals.cs</c>
    ///     because that file is over the 500-line rule; method bodies are unchanged.
    /// </summary>
    public sealed partial class WeaponSystem
    {
        private Transform ResolveNamedBoneSocket(WeaponSlot slot)
        {
            var candidates = slot switch
            {
                WeaponSlot.Hand_R => new[] { "RightHand", "Hand_R", "hand_r", "mixamorig:RightHand" },
                WeaponSlot.Hand_L => new[] { "LeftHand", "Hand_L", "hand_l", "mixamorig:LeftHand" },
                WeaponSlot.Back => new[] { "Spine", "Spine1", "spine_02", "mixamorig:Spine" },
                WeaponSlot.Hip_R => new[] { "RightUpLeg", "Thigh_R", "mixamorig:RightUpLeg" },
                WeaponSlot.Hip_L => new[] { "LeftUpLeg", "Thigh_L", "mixamorig:LeftUpLeg" },
                WeaponSlot.Chest => new[] { "Chest", "Spine2", "spine_03", "mixamorig:Spine2" },
                _ => null
            };

            if (candidates == null) return null;

            foreach (var candidate in candidates)
            {
                var match = FindChildRecursiveIgnoreCase(transform, candidate);
                if (match != null) return match;
            }

            return null;
        }

        private static Transform FindChildRecursiveIgnoreCase(Transform root, string childName)
        {
            if (root == null || string.IsNullOrWhiteSpace(childName)) return null;

            if (string.Equals(root.name, childName, StringComparison.OrdinalIgnoreCase)) return root;

            for (var i = 0; i < root.childCount; i++)
            {
                var match = FindChildRecursiveIgnoreCase(root.GetChild(i), childName);
                if (match != null) return match;
            }

            return null;
        }
    }
}
