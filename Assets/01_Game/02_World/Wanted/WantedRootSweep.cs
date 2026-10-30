// WantedRootSweep: the one Unity-side sweep. Resources.FindObjectsOfTypeAll sees HideAndDontSave objects that
// no scene/root query returns, so it is the only way to find a leaked root before Install creates a fresh host.
// Called once per install (never per frame) and once from the play-exit teardown as a backstop.
using UnityEngine;
using Zombera.Wanted;

namespace Zombera.Wanted.Host
{
    public static class WantedRootSweep
    {
        /// <summary>
        ///     Destroys every leftover hidden root and logs the count exactly once per call. Officer roots are
        ///     removed before ~WantedService so the old host's OnDestroy cannot schedule them for deferred
        ///     destruction first; DestroyImmediate is deliberate here because the call is outside any frame loop.
        /// </summary>
        public static int DestroyLeftovers()
        {
            GameObject[] objects = Resources.FindObjectsOfTypeAll<GameObject>();
            int destroyed = DestroyMatches(objects, false);
            destroyed += DestroyMatches(objects, true);
            Debug.Log("[Wanted] hidden-root sweep: destroyed " + destroyed + " leftover root(s).");
            return destroyed;
        }

        /// <summary>The sweep rule applied to a live object; shared by Install and the probe's diagnostics.</summary>
        public static bool IsLeftover(GameObject candidate)
        {
            if (candidate == null) return false;
            return WantedRootSweepRule.ShouldDestroy(
                candidate.name,
                candidate.transform.parent != null,
                (candidate.hideFlags & HideFlags.HideAndDontSave) == HideFlags.HideAndDontSave);
        }

        private static int DestroyMatches(GameObject[] objects, bool serviceRoots)
        {
            int destroyed = 0;
            for (int i = 0; i < objects.Length; i++)
            {
                GameObject candidate = objects[i];
                if (!IsLeftover(candidate)) continue;
                bool isService = candidate.name == WantedRootSweepRule.ServiceRootName;
                if (isService != serviceRoots) continue;
                Object.DestroyImmediate(candidate);
                destroyed++;
            }
            return destroyed;
        }
    }
}
