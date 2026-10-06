using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Insets the portrait image so it sits inside the card frame instead of running to the card's edges.
    /// </summary>
    /// <remarks>
    ///     THE CAUSE WAS THE ANCHORS, NOT THE SIZE. <c>PortraitImage</c> was anchored <c>x: 0 -> 1</c> - the full
    ///     width of the card - with a 2 px <c>sizeDelta</c> inset, so it met both edges by construction. No offset
    ///     value could have fixed that; the anchors had to change.
    ///     <para>
    ///         THE INSET COMES FROM A COLUMN PROFILE OF THE FRAME, not from taste. Counting gold pixels per column
    ///         across <c>Card_Frame</c> puts the border band at roughly the outer 9% on the left and 5% on the
    ///         right, with the dark face between. The two sides differ because the art is not symmetric, so the
    ///         inset is set per side rather than as one margin.
    ///     </para>
    ///     <para>
    ///         THE VERTICAL ANCHORS ARE LEFT ALONE. They were already <c>0.24 -> 0.76</c>, which sits correctly
    ///         between the name plate and the bars - the portrait was only ever wrong across, so only across is
    ///         changed.
    ///     </para>
    /// </remarks>
    public static class WorldHudPortraitInsetArt
    {
        public const string JobName = "hud-portrait-inset";

        private const string SlotPrefix = "Portrait_";
        private const string ImageName = "PortraitImage";

        /// <summary>Where the frame's face begins, as a fraction of the frame sprite.</summary>
        private const float FaceLeft = 0.09f;

        private const float FaceRight = 0.95f;

        [MenuItem("Tools/World/HUD — Inset Portrait Image", priority = -485)]
        public static void ApplyFromMenu()
        {
            var report = Apply(out var ok);
            if (ok) Debug.Log("[WorldHudPortraitInsetArt] " + report);
            else Debug.LogError("[WorldHudPortraitInsetArt] " + report);
        }

        /// <summary>MCP entry point, queued: it loads, edits and re-saves the prefab.</summary>
        public static string QueueApply()
        {
            return EditorJobQueue.TryBegin(
                JobName,
                () =>
                {
                    var report = Apply(out var ok);
                    return ok
                        ? EditorJobResult.Success(report)
                        : EditorJobResult.Failure("portrait inset or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Apply(out bool ok)
        {
            ok = false;

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strip = prefabRoot.transform.Find("BottomBar/PortraitStrip");
                if (strip == null) return "no BottomBar/PortraitStrip in " + WorldHudPrefabAsset.Path;

                var inset = 0;
                for (var i = 0; i < strip.childCount; i++)
                {
                    var slot = strip.GetChild(i);
                    if (!slot.name.StartsWith(SlotPrefix)) continue;

                    var image = slot.Find(ImageName) as RectTransform;
                    if (image == null) return slot.name + " has no " + ImageName;

                    var anchors = image.anchorMin;
                    anchors.x = FaceLeft;
                    image.anchorMin = anchors;

                    anchors = image.anchorMax;
                    anchors.x = FaceRight;
                    image.anchorMax = anchors;

                    inset++;
                }

                if (inset == 0) return "PortraitStrip holds no " + SlotPrefix + "* slots";

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                return "inset " + inset + " portrait image(s)\n" + Verify(out ok);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        /// <summary>
        ///     Re-reads the saved prefab and checks the portrait now sits inside the frame, on every slot.
        /// </summary>
        /// <remarks>
        ///     THE CHECK IS THAT BOTH SIDES ARE INSET, not that they equal a particular number: the failure being
        ///     fixed is "the portrait meets the card's edge", and any inset at all resolves it. Asserting the exact
        ///     fraction would fail the moment somebody tunes it, which is a test that punishes use.
        /// </remarks>
        private static string Verify(out bool ok)
        {
            var builder = new StringBuilder();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(WorldHudPrefabAsset.Path);
            var strip = asset != null ? asset.transform.Find("BottomBar/PortraitStrip") : null;
            if (strip == null)
            {
                ok = false;
                return "verify FAIL: no BottomBar/PortraitStrip after save";
            }

            var slots = 0;
            var problems = 0;

            for (var i = 0; i < strip.childCount; i++)
            {
                var slot = strip.GetChild(i);
                if (!slot.name.StartsWith(SlotPrefix)) continue;

                slots++;

                var image = slot.Find(ImageName) as RectTransform;
                if (image == null)
                {
                    builder.AppendLine("  " + slot.name + " has no " + ImageName);
                    problems++;
                    continue;
                }

                if (image.anchorMin.x <= 0.001f || image.anchorMax.x >= 0.999f)
                {
                    builder.AppendLine("  " + slot.name + " portrait still spans the card's full width ("
                                       + image.anchorMin.x.ToString("0.00") + " -> " + image.anchorMax.x.ToString("0.00")
                                       + "), so it meets the frame's edges");
                    problems++;
                }
            }

            if (slots > 0)
                builder.AppendLine(string.Format("verify : {0} slot(s), portrait anchored {1:0.00} -> {2:0.00} across, "
                                                 + "{3} problem(s)", slots, FaceLeft, FaceRight, problems));

            ok = problems == 0 && slots > 0;
            if (slots == 0)
            {
                ok = false;
                builder.AppendLine("verify FAIL: no " + SlotPrefix + "* slots found");
            }

            return builder.ToString().TrimEnd();
        }
    }
}
