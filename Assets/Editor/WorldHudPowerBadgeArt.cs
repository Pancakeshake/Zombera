using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    /// <summary>
    ///     The power-level badge on each portrait card: a small plate with a number on it.
    /// </summary>
    /// <remarks>
    ///     THE NUMBER IS A PLACEHOLDER UNTIL THE RUNTIME FEEDS IT. The frame, the plate and the label all live in the
    ///     prefab so the card is visible and reviewable while editing - which is the whole reason the squad tabs
    ///     looked wrong for so long, having been built at runtime where the Scene View could not see them.
    ///     <para>
    ///         THE BADGE IS A SEPARATE NODE FROM ITS LABEL, AND IT HAS TO BE. A GameObject may host only ONE Graphic,
    ///         so the plate's <c>Image</c> and the number's <c>TextMeshProUGUI</c> cannot share a node - the same
    ///         constraint that forced the clock's plate to become a sibling. Here the label is a CHILD of the plate,
    ///         which is correct and also the only arrangement that draws the number on top of its own backing.
    ///     </para>
    ///     <para>
    ///         IT SITS OVER THE PORTRAIT'S LOWER-LEFT CORNER, as the reference card shows, so it must come AFTER
    ///         <c>PortraitImage</c> in the sibling order or the portrait paints over it.
    ///     </para>
    /// </remarks>
    public static class WorldHudPowerBadgeArt
    {
        public const string JobName = "hud-power-badge";

        private const string SlotPrefix = "Portrait_";
        private const string BadgeName = "PowerBadge";
        private const string LabelName = "PowerLabel";
        private const string PlateSprite = "Card_Square";

        /// <summary>Shown until a unit's stats are read. Deliberately not a real-looking value.</summary>
        private const string Placeholder = "--";

        /// <summary>
        ///     The badge's box, as fractions of the card - taken from a hand-tuned card, not derived.
        /// </summary>
        /// <remarks>
        ///     THIS SPAN ALREADY HAS THE SCALE BAKED INTO IT. Card 0 was scaled to (0.93, 0.59) in the Scene View,
        ///     and a non-unit scale on a UI node multiplies its whole subtree - here the number label inside it - so
        ///     it silently changed the text's size as well, and it would have stacked with any scale applied further
        ///     up the strip. The span was shrunk about the box's centre to match, which is what a scale about a
        ///     0.5/0.5 pivot does, so the badge sits exactly where it was put and the scale is now 1.
        /// </remarks>
        private static readonly Vector2 BadgeMin = new(0.0398f, 0.2974f);

        private static readonly Vector2 BadgeMax = new(0.3002f, 0.4626f);

        /// <summary>
        ///     Vertical nudge applied to the badge inside those anchors.
        /// </summary>
        /// <remarks>
        ///     TAKEN FROM A HAND-TUNED CARD, not derived. The anchors place the badge's box and this slides it down
        ///     inside that box; <c>-11</c> is what card 0 was adjusted to in the Scene View, and it exists as a
        ///     constant precisely so re-running this tool puts the badge back where it was tuned to rather than at
        ///     the neutral position its anchors alone would give.
        /// </remarks>
        private const float BadgeOffsetY = -11f;

        [MenuItem("Tools/World/HUD — Add Power Badge", priority = -484)]
        public static void ApplyFromMenu()
        {
            var report = Apply(out var ok);
            if (ok) Debug.Log("[WorldHudPowerBadgeArt] " + report);
            else Debug.LogError("[WorldHudPowerBadgeArt] " + report);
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
                        : EditorJobResult.Failure("power badge or its verification failed", report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static string Apply(out bool ok)
        {
            ok = false;

            var plate = WorldHudSquadCardArt.Sprite(PlateSprite);
            if (plate == null)
                return "no '" + PlateSprite + "' sprite on " + WorldHudSquadCardArt.KeyedPath
                       + " - run Tools > World > HUD - Slice Squad Card Art first.";

            var prefabRoot = PrefabUtility.LoadPrefabContents(WorldHudPrefabAsset.Path);
            if (prefabRoot == null) return "could not load prefab at " + WorldHudPrefabAsset.Path;

            try
            {
                var strip = prefabRoot.transform.Find("BottomBar/PortraitStrip");
                if (strip == null) return "no BottomBar/PortraitStrip in " + WorldHudPrefabAsset.Path;

                var badged = 0;
                for (var i = 0; i < strip.childCount; i++)
                {
                    var slot = strip.GetChild(i);
                    if (!slot.name.StartsWith(SlotPrefix)) continue;

                    if (!TryBadge(slot, plate, out var slotError)) return slot.name + ": " + slotError;
                    badged++;
                }

                if (badged == 0) return "PortraitStrip holds no " + SlotPrefix + "* slots";

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, WorldHudPrefabAsset.Path, out var saved);
                if (!saved) return "PrefabUtility.SaveAsPrefabAsset reported failure";

                return "badged " + badged + " card(s)\n" + Verify(out ok);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        private static bool TryBadge(Transform slot, Sprite plate, out string error)
        {
            error = null;

            var badge = slot.Find(BadgeName);
            if (badge == null)
            {
                var created = new GameObject(BadgeName, typeof(RectTransform), typeof(Image));
                badge = created.transform;
                badge.SetParent(slot, false);
            }

            var image = badge.GetComponent<Image>();
            if (image == null) image = badge.gameObject.AddComponent<Image>();
            image.sprite = plate;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            // The badge is a readout, not a control - a plate that swallowed clicks would steal them from the slot.
            image.raycastTarget = false;

            var rect = badge as RectTransform;
            if (rect == null)
            {
                error = BadgeName + " has no RectTransform";
                return false;
            }

            rect.anchorMin = BadgeMin;
            rect.anchorMax = BadgeMax;
            rect.offsetMin = new Vector2(0f, BadgeOffsetY);
            rect.offsetMax = new Vector2(0f, BadgeOffsetY);

            if (!TryLabel(badge, out error)) return false;

            // Last, so it draws over the portrait corner it sits on - the same rule the crown follows, and for the
            // same reason. Conditional so a re-run cannot swap it with whatever is currently last.
            var last = slot.childCount - 1;
            if (badge.GetSiblingIndex() != last) badge.SetSiblingIndex(last);

            return true;
        }

        private static bool TryLabel(Transform badge, out string error)
        {
            error = null;

            var label = badge.Find(LabelName);
            if (label == null)
            {
                var created = new GameObject(LabelName, typeof(RectTransform), typeof(TextMeshProUGUI));
                label = created.transform;
                label.SetParent(badge, false);
            }

            var text = label.GetComponent<TextMeshProUGUI>();
            if (text == null)
            {
                error = LabelName + " has no TextMeshProUGUI";
                return false;
            }

            var rect = label as RectTransform;
            if (rect == null)
            {
                error = LabelName + " has no RectTransform";
                return false;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            // Only seeded when empty, so re-running never overwrites a value the game has already written.
            if (string.IsNullOrEmpty(text.text)) text.text = Placeholder;

            text.alignment = TextAlignmentOptions.Center;
            text.fontStyle = FontStyles.Bold;
            text.enableAutoSizing = true;
            text.fontSizeMin = 6f;
            text.fontSizeMax = 16f;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;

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

            var slots = 0;
            var problems = 0;
            var portraitMostly = 0;

            for (var i = 0; i < strip.childCount; i++)
            {
                var slot = strip.GetChild(i);
                if (!slot.name.StartsWith(SlotPrefix)) continue;

                slots++;

                var badge = slot.Find(BadgeName);
                var image = badge != null ? badge.GetComponent<Image>() : null;
                var label = badge != null ? badge.Find(LabelName) : null;
                var text = label != null ? label.GetComponent<TextMeshProUGUI>() : null;

                if (image == null || image.sprite == null)
                {
                    builder.AppendLine("  " + slot.name + " has no badge plate");
                    problems++;
                    continue;
                }

                if (text == null)
                {
                    builder.AppendLine("  " + slot.name + " badge has no number label");
                    problems++;
                    continue;
                }

                var portrait = slot.Find("PortraitImage");
                if (portrait != null && badge.GetSiblingIndex() <= portrait.GetSiblingIndex())
                {
                    builder.AppendLine("  " + slot.name + " badge is behind PortraitImage, so the portrait covers it");
                    problems++;
                }

                if (string.IsNullOrEmpty(text.text))
                {
                    builder.AppendLine("  " + slot.name + " badge is blank");
                    problems++;
                }

                portraitMostly++;
            }

            if (slots > 0)
                builder.AppendLine("verify : " + portraitMostly + " badge(s) with a '" + Placeholder
                                   + "' placeholder, " + problems + " problem(s)");

            ok = problems == 0 && slots > 0;
            return builder.ToString().TrimEnd();
        }
    }
}
