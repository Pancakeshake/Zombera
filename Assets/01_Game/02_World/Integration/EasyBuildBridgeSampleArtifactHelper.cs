using System;
using UnityEngine;

namespace Zombera.BuildingSystem
{
    internal static class EasyBuildBridgeSampleArtifactHelper
    {
        internal static bool TryResolveSampleArtifactRoot(Transform candidate, out GameObject rootObject)
        {
            rootObject = null;
            if (candidate == null) return false;

            // THE ORDER OF THESE TESTS IS THE OPTIMISATION, and it is the whole reason this predicate is cheap.
            // It runs once per transform in the world - roughly 300k of them on the 130k-renderer World scene.
            // 'childCount' is a native int read that allocates nothing, but UnityEngine.Object.name ALLOCATES a
            // fresh managed string on EVERY access. Reading the name first, as this used to, cost 24,613,606
            // bytes in a single frame - the largest allocation anywhere in the gameplay window, and the entire
            // reason one frame there measured 425 ms.
            //
            // Both tests are pure predicates over the same object, so swapping them cannot change the match:
            // a candidate still has to satisfy every one of them. It only changes how many of them get asked.
            if (candidate.childCount != 1) return false;

            var gameObject = candidate.gameObject;
            if (gameObject == null || !gameObject.name.StartsWith("Building Group", StringComparison.Ordinal))
                return false;

            var child = candidate.GetChild(0);
            if (child == null || child.gameObject == null) return false;
            if (!IsSampleArtifactChildName(child.gameObject.name)) return false;

            rootObject = gameObject;
            return true;
        }

        internal static bool IsSampleArtifactChildName(string childName)
        {
            if (string.IsNullOrWhiteSpace(childName)) return false;

            return childName.IndexOf("cube", StringComparison.OrdinalIgnoreCase) >= 0
                   || childName.IndexOf("sm_", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
