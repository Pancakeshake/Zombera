using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Puts the leader's crown on the portrait cards, lit on the first one.
    /// </summary>
    /// <remarks>
    ///     THE CROWN IS ON EVERY CARD AND ACTIVE ON ONE. Placing it only on the first card would bake "the leader is
    ///     slot 0" into the prefab's shape, so moving the leader later would mean building a node at runtime - the
    ///     exact thing that left the squad tabs showing flat rectangles in the Scene View. With a crown on every
    ///     card, the rule is one boolean per card and the art is visible while editing.
    ///     <para>
    ///         LAST SIBLING, WHICH IS THE LAYERING. uGUI draws siblings in order, so the crown has to come after the
    ///         frame - which sits at index 0 - or the border would paint over it. Index 0 is what the frame needs and
    ///         the highest index is what the crown needs; they are opposites and both matter.
    ///     </para>
    /// </remarks>
    public static class WorldHudSquadCrownArt
    {
        public const string JobName = "hud-squad-crown";

        private const string NodeName = "Crown";
        private const string SpriteName = "Card_Crown";
        private const string SlotPrefix = "Portrait_";

        /// <summary>
        ///     Where the crown sits, as fractions of the card, measured off the reference card.
        /// </summary>
        /// <remarks>
        ///     THE FRAME OF THE CARD IS LANDSCAPE AND THE SLOT IS NOT, so the crown is anchored as fractions rather
        ///     than given a pixel size: it stays in the top-left corner at any card size instead of drifting out of
        ///     the border when the strip's layout changes.
        /// </remarks>
        private static readonly Vector2 CrownMin = new(0.02f, 0.78f);

        private static readonly Vector2 CrownMax = new(0.26f, 1.02f);

        [MenuItem("Tools/World/HUD — Apply Leader Crown", priority = -486)]
        public static void ApplyFromMenu()
        {
            var report = Apply(out var ok);
            if (ok) Debug.Log("[WorldHudSquadCrownArt] " + report);
            else Debug.LogError("[WorldHudSquadCrownArt] " + report);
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
                        : EditorJobResult.Failure("leader crown or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Apply(out bool ok)
        {
            ok = false;

            var crown = WorldHudSquadCardArt.Sprite(SpriteName);
            if (crown == null)
                return "no '" + SpriteName + "' sprite on " + WorldHudSquadCardArt.KeyedPath
                       + " - run Tools > World > HUD - Slice Squad Card Art first.";

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strip = prefabRoot.transform.Find("BottomBar/PortraitStrip");
                if (strip == null) return "no BottomBar/PortraitStrip in " + WorldHudPrefabAsset.Path;

                var slots = 0;
                for (var i = 0; i < strip.childCount; i++)
                {
                    var slot = strip.GetChild(i);
                    if (!slot.name.StartsWith(SlotPrefix)) continue;

                    // THE FIRST SLOT IS THE LEADER, for now. Keeping the decision here - and the crown's presence on
                    // every card - means replacing it with a real leader lookup touches only this line.
                    if (!TryCrown(slot, crown, slots == 0, out var slotError))
                        return slot.name + ": " + slotError;

                    slots++;
                }

                if (slots == 0) return "PortraitStrip holds no " + SlotPrefix + "* slots";

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                return "crowned " + slots + " card(s), lit on the first\n" + Verify(out ok);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static bool TryCrown(Transform slot, Sprite crown, bool isLeader, out string error)
        {
            error = null;

            var node = slot.Find(NodeName);
            if (node == null)
            {
                var created = new GameObject(NodeName, typeof(RectTransform), typeof(Image));
                node = created.transform;
                node.SetParent(slot, false);
            }

            var image = node.GetComponent<Image>();
            if (image == null) image = node.gameObject.AddComponent<Image>();
            image.sprite = crown;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            // Decoration only: a crown that swallowed clicks would steal them from the slot underneath it.
            image.raycastTarget = false;

            var rect = node as RectTransform;
            if (rect == null)
            {
                error = NodeName + " has no RectTransform";
                return false;
            }

            rect.anchorMin = CrownMin;
            rect.anchorMax = CrownMax;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            // Conditional, and LAST: the frame is at index 0, so anything below it in the order is behind the border.
            // An unconditional move is also wrong on a re-run, which is the normal case for these tools.
            var last = slot.childCount - 1;
            if (node.GetSiblingIndex() != last) node.SetSiblingIndex(last);

            if (node.gameObject.activeSelf != isLeader) node.gameObject.SetActive(isLeader);

            return true;
        }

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

            var problems = 0;
            var slots = 0;
            var lit = 0;

            for (var i = 0; i < strip.childCount; i++)
            {
                var slot = strip.GetChild(i);
                if (!slot.name.StartsWith(SlotPrefix)) continue;

                slots++;

                var node = slot.Find(NodeName);
                var image = node != null ? node.GetComponent<Image>() : null;
                if (image == null || image.sprite == null)
                {
                    builder.AppendLine("  " + slot.name + " has no crown sprite");
                    problems++;
                    continue;
                }

                var border = slot.Find("Border");
                if (border != null && node.GetSiblingIndex() <= border.GetSiblingIndex())
                {
                    builder.AppendLine("  " + slot.name + " crown is behind the border, so the frame hides it");
                    problems++;
                }

                if (node.gameObject.activeSelf) lit++;
            }

            if (lit != 1)
            {
                builder.AppendLine("  " + lit + " crown(s) are lit; exactly one card is the leader");
                problems++;
            }

            builder.AppendLine("verify : " + slots + " card(s), " + lit + " crowned, " + problems + " problem(s)");
            ok = problems == 0 && slots > 0;
            return builder.ToString().TrimEnd();
        }
    }
}
