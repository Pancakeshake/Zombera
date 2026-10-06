using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>
    ///     Reverts the scene's HUD instance back onto its prefab, so the Scene View shows what the prefab says.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS NEEDED AT ALL. A prefab instance follows its prefab EXCEPT where the scene has stored an
    ///     override, and this HUD's instance in <c>Quick Play</c> carries dozens of them - tab and speed
    ///     RectTransform anchors, sizeDeltas, anchoredPositions, all left behind by earlier editing. A prefab change
    ///     to any of those properties is therefore INVISIBLE in the Scene View while the game, which lays out from
    ///     the prefab, shows the new thing. The two disagreeing is the whole symptom.
    ///     <para>
    ///         THE OVERRIDES ARE PURE JUNK, which is what makes reverting safe rather than destructive: they were
    ///         measured inert because the HorizontalLayoutGroups rewrite those same properties every layout pass. So
    ///         this is not "discarding someone's edits", it is discarding values the layout was already ignoring.
    ///     </para>
    ///     <para>
    ///         IT DOES NOT SAVE THE SCENE. A revert lives in memory and the scene is left dirty, so the Scene View
    ///         updates immediately but the change is lost on the next reload unless a person saves. That is
    ///         deliberate - saving is the one action here with a real downside, and it is one keystroke away.
    ///     </para>
    /// </remarks>
    public static class WorldHudSceneInstanceSync
    {
        [MenuItem("Tools/World/HUD — Sync Scene Instance From Prefab", priority = -492)]
        public static void SyncFromMenu()
        {
            var report = Sync(out var ok);
            if (ok) Debug.Log("[WorldHudSceneInstanceSync] " + report);
            else Debug.LogError("[WorldHudSceneInstanceSync] " + report);
        }

        /// <summary>MCP entry point. Queued like every other editor job.</summary>
        public static string QueueSync()
        {
            return EditorJobQueue.TryBegin(
                "hud-scene-instance-sync",
                () =>
                {
                    var report = Sync(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("scene instance sync failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Sync(out bool ok)
        {
            ok = false;

            var scene = SceneManager.GetActiveScene();
            var builder = new StringBuilder();
            builder.AppendLine("scene    : " + scene.name + "  (" + scene.path + ")");

            // THE ROOTS ARE SNAPSHOTTED BEFORE ANYTHING IS REVERTED, and every value is read off them up front.
            // Reverting rebuilds the instance's children - it has to, because the prefab has gained a node that the
            // instance does not have - which DESTROYS the old child objects. Walking descendants while reverting
            // therefore lands on a destroyed RectTransform and throws MissingReferenceException part-way through,
            // having reverted some instances and not others.
            var roots = new List<GameObject>();
            foreach (var sceneRoot in scene.GetRootGameObjects())
            foreach (var transform in sceneRoot.GetComponentsInChildren<Transform>(true))
            {
                var candidate = transform.gameObject;

                // Only the OUTERMOST instance root: reverting a nested one would revert its inner prefab instead of
                // this instance, which silently does nothing to the thing that needs it.
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(candidate) != candidate) continue;
                if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(candidate) != WorldHudPrefabAsset.Path)
                    continue;

                roots.Add(candidate);
            }

            foreach (var instanceRoot in roots)
            {
                var name = instanceRoot.name;
                var before = CountOverrides(instanceRoot);

                PrefabUtility.RevertPrefabInstance(instanceRoot, InteractionMode.AutomatedAction);

                builder.AppendLine("reverted : " + name + "  " + before + " override(s) dropped");
            }

            var synced = roots.Count;

            if (synced == 0)
            {
                return "no instance of " + WorldHudPrefabAsset.Path + " in scene '" + scene.name
                       + "'. Open the scene that holds the HUD, or check the prefab path.";
            }

            var readout = FindInScene(scene, "BottomBar/DayTimeBottomRight");
            if (readout != null)
                builder.AppendLine(string.Format("clock    : now {0:0}x{1:0}, plate sibling {2}",
                    readout.sizeDelta.x, readout.sizeDelta.y, PlateSibling(scene)));

            builder.AppendLine("note     : the scene is now DIRTY. Save it (Ctrl+S) to keep this; nothing was saved "
                               + "for you, because saving a scene is the one step here that cannot be undone.");
            ok = true;
            return builder.ToString().TrimEnd();
        }

        private static int CountOverrides(GameObject instanceRoot)
        {
            var count = 0;
            foreach (var transform in instanceRoot.GetComponentsInChildren<Transform>(true))
                count += PrefabUtility.GetPropertyModifications(transform.gameObject)?.Length ?? 0;

            return count;
        }

        private static RectTransform FindInScene(Scene scene, string path)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var found = root.transform.Find(path);
                if (found != null) return found as RectTransform;
            }

            return null;
        }

        private static string PlateSibling(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var bottomBar = root.transform.Find("BottomBar");
                if (bottomBar == null) continue;

                var plate = bottomBar.Find("DayTimePlate");
                var readout = bottomBar.Find("DayTimeBottomRight");
                if (plate != null && readout != null)
                    return plate.GetSiblingIndex() + " of " + bottomBar.childCount
                           + (plate.GetSiblingIndex() == readout.GetSiblingIndex() - 1 ? " (behind the clock)" : " MISPLACED");
            }

            return "not found";
        }
    }
}
