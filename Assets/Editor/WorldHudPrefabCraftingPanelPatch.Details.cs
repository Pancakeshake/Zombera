#if UNITY_EDITOR
// WorldHudPrefabCraftingPanelPatch.Details.cs
//
// The details card: its header block (recipe icon, name, category) and its footer (the quantity
// stepper and the CRAFT / QUEUE buttons).
//
// WHY THE HEADER NEEDED REBUILDING. The icon frame was anchored at (0, 0.5) with pivot (0, 0.5) and
// pushed 35 px down and 35 px right of the header's centre line, which put it at x 35..105 and, more
// importantly, at 10..80 px from the top of the card - straight through the "Operator: ..." strip at
// 10..30 px. The name did not clear it either: the name starts at x 80 and the icon ran to 105, so the
// two overlapped horizontally as well as vertically. Every element below the header was fine, which is
// why the symptom looked like one stray clipping rather than a header that had never been aligned.
//
// WHY THE BUTTON PLATES ARE REPAINTED WHITE. The plates were authored at (0.20, 0.20, 0.18) on a card
// of (0.20, 0.20, 0.19) - all but identical, so the buttons were present, correctly sized, and
// invisible. The first reading of that was "the tint matches the card, so lighten the tint", and it was
// wrong: measured on the rendered frame, a plate at (0.32, 0.31, 0.28) still came out at rgb 3, because
// the SPRITE is bright and a 0.2-0.3 tint multiplies it down into the page's own black. Forcing the
// plate to white renders it at rgb 28, which is the range the squad page's plates use. The fix is the
// tint reaching full brightness, not a slightly larger dark number.

using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.Editor
{
    public static partial class WorldHudPrefabCraftingPanelPatch
    {
        // ── Details header ───────────────────────────────────────────────────────────────────

        /// <summary>Height and top offset of the "Operator: ..." strip.</summary>
        private const float DetailContextHeight = 22f;

        private const float DetailContextTop = 8f;

        /// <summary>
        ///     Height of the recipe header block, and where it starts below the card's top edge.
        /// </summary>
        /// <remarks>
        ///     The top offset must clear the context strip above it. <c>DetailHeaderTop</c> is greater
        ///     than <c>DetailContextTop + DetailContextHeight</c>, and the verification asserts that
        ///     relationship rather than the two numbers, because it is the relationship that was broken.
        /// </remarks>
        private const float DetailHeaderHeight = 88f;

        private const float DetailHeaderTop = 36f;

        private const float DetailIconSize = 72f;
        private const float DetailIconLeft = 10f;

        /// <summary>Left edge of the name and category, clear of the icon frame.</summary>
        private const float DetailTextLeft = 94f;

        private const float DetailTextRight = 14f;

        // ── Footer ───────────────────────────────────────────────────────────────────────────

        /// <summary>Height of the details card's footer block, measured from its bottom edge.</summary>
        private const float ControlsHeight = 88f;

        private const float ControlsBottomInset = 8f;

        /// <summary>Height of the CRAFT and QUEUE buttons.</summary>
        private const float ActionButtonHeight = 44f;

        /// <summary>Gap between the quantity row and the action buttons below it.</summary>
        private const float ControlsRowGap = 8f;

        /// <summary>
        ///     Height of the quantity row, DERIVED so it cannot drift from the two constants it sits
        ///     between: whatever the footer has left once the buttons and the gap are taken.
        /// </summary>
        private const float QuantityRowHeight = ControlsHeight - ActionButtonHeight - ControlsRowGap;

        /// <summary>Width of the two stepper buttons, and of the MAX button.</summary>
        private const float StepperWidth = 42f;

        private const float MaxButtonWidth = 88f;

        /// <summary>Gap between the stepper, the readout and MAX.</summary>
        private const float ControlGap = 8f;

        /// <summary>Vertical padding inside the quantity row, above and below the stepper plates.</summary>
        private const float StepperVerticalPadding = 4f;

        /// <summary>
        ///     Tint for the details card's button plates.
        /// </summary>
        /// <remarks>
        ///     WHITE WOULD BE TOO LOUD AND THE AUTHORED DARK WAS INVISIBLE, and the measurements bracket it
        ///     exactly: the card renders at rgb 12, the plate at white renders at rgb 58, and at the
        ///     authored (0.20, 0.20, 0.18) it rendered at rgb 3 - the same as the card, so the button
        ///     disappeared into it. 0.75 lands the plate near rgb 43: unmistakably a control, without being
        ///     the brightest thing on the page. The tint, not the art, was always the problem.
        /// </remarks>
        private static readonly Color ActionPlateColor = new Color(0.75f, 0.75f, 0.75f, 1f);

        /// <summary>
        ///     Lays the context strip and the recipe header so neither reaches into the other.
        /// </summary>
        private static void LayoutDetailsHeader(Transform craft)
        {
            var details = craft.Find(TabPath + "/DetailsPanel");
            if (details == null)
            {
                Debug.LogWarning("[WorldHudPrefabCraftingPanel] DetailsPanel is missing.");
                return;
            }

            SetTopStrip(details.Find("ContextText") as RectTransform, DetailContextTop, DetailContextHeight);

            if (details.Find("Header") is not RectTransform header)
            {
                Debug.LogWarning("[WorldHudPrefabCraftingPanel] DetailsPanel/Header is missing.");
                return;
            }

            SetTopStrip(header, DetailHeaderTop, DetailHeaderHeight);

            // The icon is centred in the header block and pinned to its left edge, so it can only be as
            // tall as the block and can never climb into the strip above it.
            if (header.Find("IconFrame") is RectTransform icon)
            {
                icon.anchorMin = new Vector2(0f, 0.5f);
                icon.anchorMax = new Vector2(0f, 0.5f);
                icon.pivot = new Vector2(0f, 0.5f);
                icon.sizeDelta = new Vector2(DetailIconSize, DetailIconSize);
                icon.anchoredPosition = new Vector2(DetailIconLeft, 0f);
            }

            // The two text lines split the header evenly: name above, category below.
            LayoutHeaderLine(header, "Name", DetailHeaderHeight * 0.5f, DetailHeaderHeight * 0.5f);
            LayoutHeaderLine(header, "Category", 0f, DetailHeaderHeight * 0.5f);
        }

        /// <summary>Stretches a child along the top of its parent, at a fixed height and top offset.</summary>
        private static void SetTopStrip(RectTransform rect, float topOffset, float height)
        {
            if (rect == null) return;

            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(-20f, height);
            rect.anchoredPosition = new Vector2(0f, -topOffset);
        }

        /// <summary>
        ///     Places one line of the header to the right of the icon, at a height measured up from the
        ///     header's bottom edge.
        /// </summary>
        private static void LayoutHeaderLine(RectTransform header, string childName, float bottom, float height)
        {
            if (header.Find(childName) is not RectTransform line) return;

            line.anchorMin = Vector2.zero;
            line.anchorMax = Vector2.one;
            line.offsetMin = new Vector2(DetailTextLeft, bottom);
            line.offsetMax = new Vector2(-DetailTextRight, -(DetailHeaderHeight - bottom - height));
        }

        // ── Footer ───────────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Re-lays the details card's footer as two rows: a quantity stepper, then CRAFT and QUEUE.
        /// </summary>
        /// <remarks>
        ///     THE OLD GEOMETRY OVERLAPPED ITSELF. Minus, Plus and Max were all anchored to the same
        ///     point with hand-typed offsets: Plus was 105 px wide with its pivot hanging 22.5 px past the
        ///     right edge, Max was 80 px wide pinned at that same edge, and the two occupied the same 80 px
        ///     - while QtyText stretched underneath both of them. Nothing shared a baseline, and the
        ///     stepper sat 15 px above the row it belonged to.
        ///     <para>
        ///         The row is now built from the outside in: the steppers and MAX are pinned to their own
        ///         edges and the quantity readout fills what is left between them, so no two things can
        ///         claim the same space at any width.
        ///     </para>
        /// </remarks>
        private static void LayoutDetailsControls(Transform craft)
        {
            var controls = craft.Find(TabPath + "/DetailsPanel/Controls");
            if (controls == null)
            {
                Debug.LogWarning("[WorldHudPrefabCraftingPanel] DetailsPanel/Controls is missing.");
                return;
            }

            if (controls is RectTransform controlsRect)
            {
                controlsRect.anchorMin = Vector2.zero;
                controlsRect.anchorMax = new Vector2(1f, 0f);
                controlsRect.offsetMin = new Vector2(10f, ControlsBottomInset);
                controlsRect.offsetMax = new Vector2(-10f, ControlsBottomInset + ControlsHeight);
            }

            LayoutQuantityRow(controls);
            LayoutActionButtons(controls);
            ApplyActionPlateColours(controls);
        }

        private static void LayoutQuantityRow(Transform controls)
        {
            if (controls.Find("QuantityRow") is not RectTransform row)
            {
                Debug.LogWarning("[WorldHudPrefabCraftingPanel] Controls/QuantityRow is missing.");
                return;
            }

            // Bottom-up rather than top-down: the quantity row sits directly above the action buttons,
            // so the three vertical constants cannot disagree about where the gap is.
            row.anchorMin = new Vector2(0f, 0f);
            row.anchorMax = new Vector2(1f, 0f);
            row.pivot = new Vector2(0.5f, 0f);
            row.offsetMin = new Vector2(0f, ActionButtonHeight + ControlsRowGap);
            row.offsetMax = new Vector2(0f, ControlsHeight);

            SetEdgeAnchored(row, "Minus", 0f, 0f, StepperWidth);
            SetEdgeAnchored(row, "Plus", 1f, -(MaxButtonWidth + ControlGap), StepperWidth);
            SetEdgeAnchored(row, "Max", 1f, 0f, MaxButtonWidth);

            // The readout fills the gap the three fixed pieces leave, rather than being stretched under
            // them and relying on the text being short enough to miss them.
            if (row.Find("QtyText") is not RectTransform qty) return;

            qty.anchorMin = Vector2.zero;
            qty.anchorMax = Vector2.one;
            qty.offsetMin = new Vector2(StepperWidth + ControlGap, 0f);
            qty.offsetMax = new Vector2(-(MaxButtonWidth + ControlGap + StepperWidth + ControlGap), 0f);
        }

        /// <summary>
        ///     Pins a child to one horizontal edge of its parent, vertically centred and inset to fit.
        /// </summary>
        /// <param name="edge">0 for the left edge, 1 for the right.</param>
        /// <param name="offset">Offset from that edge; negative moves left.</param>
        private static void SetEdgeAnchored(RectTransform parent, string childName, float edge, float offset,
            float width)
        {
            if (parent.Find(childName) is not RectTransform child) return;

            var pivotX = edge <= 0f ? 0f : 1f;
            child.anchorMin = new Vector2(edge, 0.5f);
            child.anchorMax = new Vector2(edge, 0.5f);
            child.pivot = new Vector2(pivotX, 0.5f);
            child.sizeDelta = new Vector2(width, QuantityRowHeight - StepperVerticalPadding * 2f);
            child.anchoredPosition = new Vector2(offset, 0f);
        }

        private static void LayoutActionButtons(Transform controls)
        {
            SetBottomButton(controls, "CraftButton", 0f, 0.5f, 0f, -ColumnGutter * 0.5f);
            SetBottomButton(controls, "QueueButton", 0.5f, 1f, ColumnGutter * 0.5f, 0f);
        }

        /// <summary>Anchors an action button to the bottom of the controls block, filling half its width.</summary>
        private static void SetBottomButton(Transform controls, string childName,
            float left, float right, float innerInset, float outerInset)
        {
            if (controls.Find(childName) is not RectTransform child) return;

            child.anchorMin = new Vector2(left, 0f);
            child.anchorMax = new Vector2(right, 0f);
            child.pivot = new Vector2(0.5f, 0f);
            child.offsetMin = new Vector2(innerInset, 0f);
            child.offsetMax = new Vector2(outerInset, ActionButtonHeight);
        }

        /// <summary>Repaints every clickable plate in the footer so it is lighter than the card behind it.</summary>
        private static void ApplyActionPlateColours(Transform controls)
        {
            PaintPlate(controls.Find("QuantityRow/Minus"));
            PaintPlate(controls.Find("QuantityRow/Plus"));
            PaintPlate(controls.Find("QuantityRow/Max"));
            PaintPlate(controls.Find("CraftButton"));
            PaintPlate(controls.Find("QueueButton"));
        }

        private static void PaintPlate(Transform target)
        {
            if (target == null) return;

            var image = target.GetComponent<Image>();
            if (image == null) return;

            image.color = ActionPlateColor;
        }

        // ── Verification ─────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     The context strip and the recipe header must not share any vertical space.
        /// </summary>
        /// <remarks>
        ///     Asserts the RELATIONSHIP rather than the two offsets, because the relationship is what
        ///     broke: both numbers were individually reasonable and the icon still landed on the text.
        /// </remarks>
        private static void CheckDetailsHeader(Transform craft, StringBuilder report)
        {
            var details = craft.Find(TabPath + "/DetailsPanel");
            if (details == null) return;

            if (details.Find("ContextText") is not RectTransform context) return;
            if (details.Find("Header") is not RectTransform header) return;

            var contextBottom = -context.anchoredPosition.y + context.sizeDelta.y;
            var headerTop = -header.anchoredPosition.y;

            if (contextBottom <= headerTop + 0.01f) return;
            report.AppendLine($"the operator strip (ends {contextBottom:0.#}) overlaps the recipe header " +
                              $"(starts {headerTop:0.#})");
        }
    }
}
#endif
