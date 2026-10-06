using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zombera.Editor
{
    /// <summary>
    ///     Takes the power badge on the scene's first card and makes it the prefab's default for every card.
    /// </summary>
    /// <remarks>
    ///     WHY THIS READS THE SCENE AT ALL. A badge nudged in the Scene View is an UNSAVED edit living in Unity's
    ///     memory - the <c>.unity</c> file on disk still holds the old values and a prefab-instance override only
    ///     appears in it once the scene is saved. So neither the prefab nor the scene file can be read to recover
    ///     it; the live scene has to be asked. That also makes this the one tool here that cannot be re-derived
    ///     later, which is why it REPORTS the values it copied - they belong in the source once they are settled.
    /// </remarks>
    public static class WorldHudBadgeDefaults
    {
        private const string SlotPrefix = "Portrait_";
        private const string FirstCard = "Portrait_0";
        private const string BadgeName = "PowerBadge";
        private const string BadgePath = "BottomBar/PortraitStrip/" + FirstCard + "/" + BadgeName;

        [MenuItem("Tools/World/HUD — Make Card 0's Badge The Default", priority = -483)]
        public static void CaptureFromMenu()
        {
            var report = Capture(out var ok);
            if (ok) Debug.Log("[WorldHudBadgeDefaults] " + report);
            else Debug.LogError("[WorldHudBadgeDefaults] " + report);
        }

        /// <summary>MCP entry point, queued: it reads the live scene and re-saves the prefab.</summary>
        public static string QueueCapture()
        {
            return EditorJobQueue.TryBegin(
                "hud-badge-defaults",
                () =>
                {
                    var report = Capture(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("could not take card 0's badge as the default", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Capture(out bool ok)
        {
            ok = false;

            var source = FindInScene(BadgePath);
            if (source == null)
                return "could not find '" + BadgePath + "' in the open scene. Move a card into view, or check that "
                       + "the scene holding the HUD is the active one.";

            var builder = new StringBuilder();
            builder.AppendLine("scene  : " + SceneManager.GetActiveScene().name);
            builder.AppendLine(string.Format("card 0 : anchors ({0:0.####}, {1:0.####}) -> ({2:0.####}, {3:0.####})",
                source.anchorMin.x, source.anchorMin.y, source.anchorMax.x, source.anchorMax.y));
            builder.AppendLine(string.Format("         sizeDelta ({0:0.##}, {1:0.##})  anchoredPosition ({2:0.##}, {3:0.##})"
                                             + "  pivot ({4:0.##}, {5:0.##})  scale ({6:0.###}, {7:0.###}, {8:0.###})",
                source.sizeDelta.x, source.sizeDelta.y, source.anchoredPosition.x, source.anchoredPosition.y,
                source.pivot.x, source.pivot.y, source.localScale.x, source.localScale.y, source.localScale.z));

            // THE SCALE IS BAKED INTO THE ANCHORS, so the badge ends up at scale 1 and the size it was tuned to.
            // A non-unit scale on a UI node multiplies its whole subtree - here the number label inside it - so it
            // quietly changes the text's size too, and it stacks with any scale applied further up the strip. Moving
            // the span into the anchors keeps the visual result and removes both effects.
            // The box is shrunk ABOUT ITS CENTRE, which is what a scale about a 0.5/0.5 pivot does, so the badge
            // stays exactly where it was put rather than sliding toward a corner.
            var scale = source.localScale;
            var centre = (source.anchorMin + source.anchorMax) * 0.5f;
            var half = (source.anchorMax - source.anchorMin) * 0.5f;
            var bakedMin = new Vector2(centre.x - half.x * scale.x, centre.y - half.y * scale.y);
            var bakedMax = new Vector2(centre.x + half.x * scale.x, centre.y + half.y * scale.y);

            builder.AppendLine(string.Format("baked  : anchors ({0:0.####}, {1:0.####}) -> ({2:0.####}, {3:0.####})"
                                             + "  at scale 1", bakedMin.x, bakedMin.y, bakedMax.x, bakedMax.y));

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strip = prefabRoot.transform.Find("BottomBar/PortraitStrip");
                if (strip == null) return "no BottomBar/PortraitStrip in " + WorldHudPrefabAsset.Path;

                var applied = 0;
                for (var i = 0; i < strip.childCount; i++)
                {
                    var slot = strip.GetChild(i);
                    if (!slot.name.StartsWith(SlotPrefix)) continue;

                    var badge = slot.Find(BadgeName) as RectTransform;
                    if (badge == null) return slot.name + " has no " + BadgeName;

                    // COPIED WHOLE, not just the anchors: the size is fixed by sizeDelta and pivot as much as by the
                    // anchors, so taking two of the four would give a badge that is the right place and the wrong
                    // size - which is exactly the mismatch being fixed.
                    badge.anchorMin = bakedMin;
                    badge.anchorMax = bakedMax;
                    badge.sizeDelta = source.sizeDelta;
                    badge.anchoredPosition = source.anchoredPosition;
                    badge.pivot = source.pivot;
                    badge.localScale = Vector3.one;

                    applied++;
                }

                if (applied == 0) return "PortraitStrip holds no " + SlotPrefix + "* slots";

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                builder.AppendLine("applied: " + applied + " badge(s) in the prefab now match card 0");
                builder.AppendLine("note   : these are the numbers to put in WorldHudPowerBadgeArt's constants, "
                                   + "otherwise re-running that tool resets the badges to its own values.");
                ok = true;
                return builder.ToString().TrimEnd();
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>Finds the node by relative path under any root of the active scene.</summary>
        private static RectTransform FindInScene(string path)
        {
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                var found = root.transform.Find(path);
                if (found != null) return found as RectTransform;
            }

            return null;
        }
    }
}
