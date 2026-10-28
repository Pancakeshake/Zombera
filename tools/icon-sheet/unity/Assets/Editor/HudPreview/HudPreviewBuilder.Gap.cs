using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Builds the magenta placeholder used when the spec names a missing piece of art.
    /// </summary>
    /// <remarks>
    ///     A GAP IS A BARE RECT WITH A 2 PX OUTLINE AND A LABEL, never a sprite lookup. It exists so a hole in the
    ///     art is visible in the capture instead of the element silently disappearing or borrowing another sprite.
    ///     The four outline bars are stretched Images inside the placed element, and the magenta label hangs BELOW
    ///     the box, exactly where <c>compose.py</c> puts it offline, so it never covers the box or the next element's
    ///     text.
    /// </remarks>
    public static partial class HudPreviewBuilder
    {
        private const float GapOutline = 2f;
        private const float GapLabelSize = 10f;
        private const float GapLabelHeight = 12f;
        private const float GapLabelMinWidth = 120f;

        /// <summary>The 2 px drop <c>compose.py</c> uses between the box's bottom edge and the label.</summary>
        private const float GapLabelOffset = 2f;

        private static void AddGap(GameObject go, HudElement element, List<string> errors)
        {
            var parent = go.transform;

            // Top and bottom are horizontal strips; left and right are vertical ones. Offsets are expressed against
            // the same edge anchor each bar sits on, so the 2 px thickness survives any parent size.
            AddGapBar(parent, "GapTop", new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(0f, -GapOutline), Vector2.zero);
            AddGapBar(parent, "GapBottom", new Vector2(0f, 0f), new Vector2(1f, 0f),
                Vector2.zero, new Vector2(0f, GapOutline));
            AddGapBar(parent, "GapLeft", new Vector2(0f, 0f), new Vector2(0f, 1f),
                Vector2.zero, new Vector2(GapOutline, 0f));
            AddGapBar(parent, "GapRight", new Vector2(1f, 0f), new Vector2(1f, 1f),
                new Vector2(-GapOutline, 0f), Vector2.zero);

            AddGapLabel(parent, element, errors);
        }

        private static void AddGapBar(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
                                      Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;

            var image = go.GetComponent<Image>();
            image.color = MissingColour;
            image.raycastTarget = false;
        }

        private static void AddGapLabel(Transform parent, HudElement element, List<string> errors)
        {
            var go = new GameObject("GapLabel", typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            PlaceGapLabel(rect, element);

            var text = go.AddComponent<TMPro.TextMeshProUGUI>();
            ConfigureText(text, element.gap, GapLabelSize, MissingColour, TMPro.TextAlignmentOptions.MidlineLeft,
                false, errors);
        }

        /// <summary>
        ///     Puts the label's top-left under the box's bottom-left, at the same x, with the box's width but never less
        ///     than 120 design px. The parent IS the box, so its bottom-left corner is the anchor and the pivot is the
        ///     label's own top-left; growing downward is what keeps the text off the box, as <c>compose.py</c>'s
        ///     <c>ly = y + h + 2</c> does offline.
        /// </summary>
        private static void PlaceGapLabel(RectTransform rect, HudElement element)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(0f, -GapLabelOffset);
            rect.sizeDelta = new Vector2(Mathf.Max(element.w, GapLabelMinWidth), GapLabelHeight);
        }
    }
}
