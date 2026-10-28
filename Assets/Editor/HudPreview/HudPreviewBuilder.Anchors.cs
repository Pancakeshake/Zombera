using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Places an element's RectTransform from <c>x/y/w/h/rot</c> and the <c>anchor</c> token.
    /// </summary>
    /// <remarks>
    ///     TWO KINDS OF PLACEMENT. Corner and edge anchors pin the box by its centre: pivot (0.5, 0.5), sizeDelta
    ///     (w, h), and anchoredPosition = element centre minus the anchor point, with the design's top-left origin
    ///     flipped into uGUI's bottom-left one. TS/BS and FILL stretch instead, so their margins are written straight
    ///     into offsetMin/offsetMax and sizeDelta is derived by the RectTransform.
    ///     <para>
    ///         THE FRAME IS THE DESIGN FRAME, 1672x940. Every frame-relative value below is measured in those units,
    ///         so the formula is the offline resolver's, not a guess from the captured pixels.
    ///     </para>
    ///     <para>
    ///         ROTATION IS ALWAYS THE LAST STEP. It turns the completed box about its centre, whichever placement
    ///         branch built it.
    ///     </para>
    /// </remarks>
    public static partial class HudPreviewBuilder
    {
        private enum HudAnchor
        {
            TL,
            TR,
            BL,
            BR,
            T,
            B,
            TS,
            BS,
            Fill
        }

        /// <summary>Writes anchors, size/offsets and rotation for one element.</summary>
        private static void Place(RectTransform rect, HudElement element, Vector2 frame, List<string> errors)
        {
            var anchor = AnchorFor(element.anchor, element.name, errors);
            rect.pivot = new Vector2(0.5f, 0.5f);

            switch (anchor)
            {
                case HudAnchor.TS:
                    PlaceStretch(rect, element, frame, true);
                    break;
                case HudAnchor.BS:
                    PlaceStretch(rect, element, frame, false);
                    break;
                case HudAnchor.Fill:
                    PlaceFill(rect, element, frame);
                    break;
                default:
                    PlacePoint(rect, element, frame, anchor);
                    break;
            }

            rect.localEulerAngles = new Vector3(0f, 0f, element.rot);
        }

        /// <summary>Reads the anchor token; absent means TL, unknown is reported and falls back to TL.</summary>
        private static HudAnchor AnchorFor(string value, string name, List<string> errors)
        {
            if (string.IsNullOrEmpty(value)) return HudAnchor.TL;
            if (System.Enum.TryParse(value, true, out HudAnchor anchor)) return anchor;

            errors.Add("'" + name + "' has unknown anchor '" + value + "' - using TL");
            return HudAnchor.TL;
        }

        /// <summary>Pins the box by its centre for the four corners and the two edge anchors.</summary>
        private static void PlacePoint(RectTransform rect, HudElement element, Vector2 frame, HudAnchor anchor)
        {
            var min = AnchorMin(anchor);
            rect.anchorMin = min;
            rect.anchorMax = AnchorMax(anchor);

            // Top-left design origin, up-positive RectTransform: the centre's y is the frame height minus y+h/2.
            var centre = new Vector2(element.x + element.w * 0.5f, frame.y - (element.y + element.h * 0.5f));
            var point = new Vector2(min.x * frame.x, min.y * frame.y);
            rect.anchoredPosition = centre - point;
            rect.sizeDelta = new Vector2(element.w, element.h);
        }

        /// <summary>
        ///     Edge-pins TS/BS with the horizontal margins x and 1672-(x+w); the vertical placement and height are the
        ///     same as T/B.
        /// </summary>
        private static void PlaceStretch(RectTransform rect, HudElement element, Vector2 frame, bool top)
        {
            var edge = top ? 1f : 0f;
            rect.anchorMin = new Vector2(0f, edge);
            rect.anchorMax = new Vector2(1f, edge);

            var bottom = top ? -(element.y + element.h) : frame.y - (element.y + element.h);
            var topEdge = top ? -element.y : frame.y - element.y;
            rect.offsetMin = new Vector2(element.x, bottom);
            rect.offsetMax = new Vector2(-(frame.x - (element.x + element.w)), topEdge);
        }

        /// <summary>Stretches on both axes, with x, 1672-(x+w), y and 940-(y+h) as the four margins.</summary>
        private static void PlaceFill(RectTransform rect, HudElement element, Vector2 frame)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(element.x, frame.y - (element.y + element.h));
            rect.offsetMax = new Vector2(-(frame.x - (element.x + element.w)), -element.y);
        }

        /// <summary>Anchor minimum per token: corners and T/B are points, TS/BS/FILL span an axis.</summary>
        private static Vector2 AnchorMin(HudAnchor anchor)
        {
            return anchor switch
            {
                HudAnchor.TL => new Vector2(0f, 1f),
                HudAnchor.TR => new Vector2(1f, 1f),
                HudAnchor.BL => new Vector2(0f, 0f),
                HudAnchor.BR => new Vector2(1f, 0f),
                HudAnchor.T => new Vector2(0.5f, 1f),
                HudAnchor.B => new Vector2(0.5f, 0f),
                HudAnchor.TS => new Vector2(0f, 1f),
                HudAnchor.BS => new Vector2(0f, 0f),
                _ => Vector2.zero
            };
        }

        /// <summary>Anchor maximum per token; a point anchor repeats its minimum.</summary>
        private static Vector2 AnchorMax(HudAnchor anchor)
        {
            return anchor switch
            {
                HudAnchor.TL => new Vector2(0f, 1f),
                HudAnchor.TR => new Vector2(1f, 1f),
                HudAnchor.BL => new Vector2(0f, 0f),
                HudAnchor.BR => new Vector2(1f, 0f),
                HudAnchor.T => new Vector2(0.5f, 1f),
                HudAnchor.B => new Vector2(0.5f, 0f),
                HudAnchor.TS => new Vector2(1f, 1f),
                HudAnchor.BS => new Vector2(1f, 0f),
                _ => Vector2.one
            };
        }
    }
}
