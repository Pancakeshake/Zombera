using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Row geometry for the Body tab's two-line slider controls: the reference's column boundaries and the
    ///     row pitch that makes nine rows fill the scroll viewport.
    /// </summary>
    /// <remarks>
    ///     WHY THIS LIVES IN THE RUNTIME AND NOT IN THE EDITOR BUILDER. <c>CharacterCreatorUiLayoutBuilder</c> sets
    ///     each row's header and slider as absolutely placed rects - anchors, <c>anchoredPosition</c> and
    ///     <c>sizeDelta</c> - and all of it is discarded the moment the game runs. The row carries a
    ///     <c>VerticalLayoutGroup</c> and the header a <c>HorizontalLayoutGroup</c>, and both are built with
    ///     <c>childControlWidth</c>, so each child's rect is DERIVED from its <see cref="LayoutElement" /> and its
    ///     position is then overwritten by the group. Authored geometry is not read at all.
    ///     <para>
    ///         The runtime rebuilds these objects on every <c>OnEnable</c>/<c>OnValidate</c>, so the sizes it hands
    ///         to the layout groups are the only values that survive. Constraining them here is therefore the only
    ///         place the reference's columns can be enforced - which is what the previous editor-only pass was
    ///         missing, and why the rows still stretched the full width of the plate.
    ///     </para>
    /// </remarks>
    public static partial class CharacterCreatorBodyTabHelper
    {
        // ================================================================== reference columns
        //
        // Fractions of the row's own width, measured off CharacterCreator.png: the label occupies the left fifth, the
        // slider track runs from about 20% to 82%, and the value readout hugs the right edge. The art's plate is
        // 676 wide, so 0.20 is 135px and 0.82 is 554px - which is where its sliders and its "0.50" readouts start
        // and stop.

        public const float LabelColumnStart = 0.02f;

        /// <summary>Size of a row's glyph, in design units.</summary>
        /// <remarks>
        ///     THE GLYPH IS THE ONLY THING ON THE HEADER LINE NOW. With the caption gone there is nothing to lay out
        ///     beside it, so it is sized to the header rather than to the header minus a word.
        ///     <para>
        ///         SIZED AGAINST THE ROW, NOT AGAINST THE OLD CAPTION. The rows carry no caption and no readout of
        ///         their own, so a 46-unit glyph left more than half of every row empty and the icons read as bullet
        ///         points beside the sliders rather than as the subject of the row.
        ///     </para>
        ///     <para>
        ///         THIS IS THE WHOLE ENTRY'S HEIGHT, and the entry is an icon with a word pill under it. Fitting it to
        ///         a square of this size is what the image's own aspect then narrows - so the icon square inside comes
        ///         out around two thirds of this figure. It is deliberately a little under the row height so the entry
        ///         does not touch the rows above and below.
        ///     </para>
        /// </remarks>
        public const float RowIconSize = 104f;

        /// <summary>Where the glyph's column ends and the slider's begins.</summary>
        /// <remarks>
        ///     THE GLYPH'S COLUMN, not a label's. It used to mark where a caption ended and the track began, at a fifth
        ///     of the row; with the row on one line it is simply the width the glyph and its margin take, and the slider
        ///     is handed everything after it rather than a span of its own.
        ///     <para>
        ///         RAISED WITH THE GLYPH, because this is the boundary the glyph has to fit inside: a 72-unit icon in a
        ///         column that ends at 10% of a 586-unit row would be laid out into 59 units and squashed.
        ///     </para>
        /// </remarks>
        public const float SliderColumnStart = 0.175f;

        public const float SliderColumnEnd = 0.99f;

        /// <summary>
        ///     How much of the row's width the slider leaves free at its right edge, where the scrollbar is drawn.
        /// </summary>
        /// <remarks>
        ///     THE SCROLLBAR IS AN OVERLAY, NOT A RESERVED COLUMN. The viewport runs the full width of the panel and the
        ///     bar is painted across its right edge, so a slider taking all the room the glyph column leaves had its last
        ///     stretch - and its handle at full travel - sitting underneath the bar. Five per cent of the row clears it
        ///     at every width the panel is built at. This is applied to the SLIDER rather than the row so the glyph
        ///     column and the row's own edges stay exactly where the art puts them.
        /// </remarks>
        public const float ScrollbarClearance = 0.05f;

        /// <summary>Gap between the slider and the value readout, as a fraction of the row's width.</summary>
        public const float ValueColumnGap = 0.005f;

        /// <summary>
        ///     Name of the flexible spacer child inside a row's header line.
        /// </summary>
        /// <remarks>
        ///     Two lines, not one, because the header line is a horizontal group that packs left: label, then spacer,
        ///     then the readout. Without the spacer the readout sits immediately after the label, in the middle of the
        ///     row and over the slider, instead of against the right edge where the art puts it.
        /// </remarks>
        public const string HeaderSpacerName = "HeaderSpacer";

        /// <summary>The header's child order, as a name list, for the editor probe's trace.</summary>
        public static string ChildOrder(RectTransform headerRow)
        {
            if (headerRow == null) return "-";

            var order = string.Empty;
            for (var i = 0; i < headerRow.childCount; i++)
            {
                if (i > 0) order += ",";
                order += headerRow.GetChild(i).name;
            }

            return order;
        }

        /// <summary>
        ///     The slider visual scale for a row of a given height, for code that has the row but not the viewport.
        /// </summary>
        /// <remarks>
        ///     The row IS the pitch - the rows sit edge to edge on a zero gap - so a row can resolve its own scale
        ///     without being handed the viewport it was laid out in. That is what lets
        ///     <see cref="CharacterCreatorSliderVisuals" /> re-derive the scale once a frame after the layout has
        ///     settled, instead of holding a figure that was measured before the panel had a size.
        /// </remarks>
        public static float SliderScaleForRowHeight(float rowHeight)
        {
            if (rowHeight < MinimumColumnWidth) return MinSliderVisualScale;

            return SliderVisualScale(rowHeight);
        }

        /// <summary>Smallest a column is allowed to become before the fractions are abandoned as unusable.</summary>
        private const float MinimumColumnWidth = 4f;

        /// <summary>Smallest row height the pitch will settle for, in design units.</summary>
        private const float MinimumRowHeight = 30f;

        /// <summary>The header line's height, in design units: the value the rows are authored with.</summary>
        public const float HeaderLineHeight = 32f;

        // ================================================================== row pitch
        //
        // The art's nine rows sit on a 65px pitch inside a 679px plate, and each row leaves about 9px of air at its
        // foot - so the rows are what fills the plate, and the pitch is DERIVED from the live viewport rather than
        // declared. The art's own figures only supply the SHARE of a row that is block and the share that is air,
        // which is what sizes the slider's hit area inside the pitch.
        //
        // Getting this wrong is not subtle, and both ways of getting it wrong have been measured here. Counting the
        // air twice - once inside the row's height and again as group spacing - cost nine rows of 74.3 in a 773.7
        // viewport, which overflows the panel. Taking the row height from the pitch's BLOCK share instead of the whole
        // pitch cost the reverse, and left the stack short of the bottom.

        /// <summary>Art row pitch: the distance from one row's header line to the next row's.</summary>
        public const float ReferenceRowPitch = 65f;

        /// <summary>Art height of the block inside one pitch (header line plus slider line).</summary>
        public const float ReferenceRowBlockHeight = 56f;

        /// <summary>Share of a pitch that is block rather than air; the air is what bounds a row's slider hit area.</summary>
        private const float RowBlockPitchShare = ReferenceRowBlockHeight / ReferenceRowPitch;

        /// <summary>Typical scroll viewport height, used only when the live rect cannot be measured yet.</summary>
        private const float FallbackViewportHeight = 613f;

        /// <summary>Art width of the control plate, used only when the live rect cannot be measured yet.</summary>
        private const float FallbackPlateWidth = 1442f;

        /// <summary>Rows the Body tab lays out. Named so the pitch calculation cannot drift from the catalog loop.</summary>
        public const int BodyRowCount = 9;

        /// <summary>
        ///     Rows that fill the viewport, and therefore the divisor the pitch is taken from.
        /// </summary>
        /// <remarks>
        ///     THE PITCH IS NO LONGER THE VIEWPORT DIVIDED BY <see cref="BodyRowCount" />, and that divisor is the whole
        ///     of what made the rows cramped. Nine rows that exactly fill the viewport cannot scroll - the content is
        ///     the viewport, so there is nothing to scroll to - and every row is therefore pinned to a ninth of the
        ///     area whether or not the panel has room to spare. Measured at the time of the change: a 576.4-unit
        ///     viewport gave nine 64.0-unit rows on a zero gap, which is what a 4-unit track and a 12-unit handle were
        ///     sharing with a 46-unit glyph.
        ///     <para>
        ///         Dividing by FIVE instead leaves the rows half again as tall and pushes the remaining four rows past
        ///         the foot of the viewport, where the ScrollRect reveals them. So this single figure decides both the
        ///         size of a row and whether the list scrolls at all - it is not a cosmetic count, and lowering it
        ///         further does not scale the rows without bound because <see cref="MinimumRowHeight" /> and the row
        ///         block's own need eventually bind.
        ///     </para>
        ///     <para>
        ///         LOWERED AGAIN WHEN THE ROWS GAINED THEIR WORD PILLS. Each row now wears the art's own entry - an
        ///         icon square with a word pill stacked under it - which is about 1.4 times as tall as it is wide, so
        ///         at six rows the icon inside it came out SMALLER than the bare glyph it replaced. The icon can only
        ///         grow if the row does.
        ///     </para>
        /// </remarks>
        public const int BodyVisibleRowCount = 5;

        /// <summary>
        ///     The area the nine rows are laid out in, in design units.
        /// </summary>
        /// <remarks>
        ///     Measured from the live viewport rather than hardcoded, because the panel is sized in ART pixels scaled
        ///     per axis by the canvas - so the design size is a function of the display, not a constant.
        /// </remarks>
        public static Vector2 MeasureBodySliderRowsArea(RectTransform rowParent)
        {
            var parent = rowParent != null ? rowParent.parent as RectTransform : null;
            var width = parent != null ? parent.rect.width : 0f;
            var height = parent != null ? parent.rect.height : 0f;

            if (width < MinimumColumnWidth) width = FallbackPlateWidth;
            if (height < MinimumRowHeight) height = FallbackViewportHeight;

            return new Vector2(width, height);
        }

        /// <summary>
        ///     Shrinks the slider's hit area so one row cannot demand more height than the pitch can give it.
        /// </summary>
        /// <remarks>
        ///     The controller's hit area is 28 units and the header line 32, so a row asks for 60 against a pitch that -
        ///     with the pitch now taken from <see cref="BodyVisibleRowCount" /> - is well clear of it. The clamp is kept
        ///     because the pitch is a MEASUREMENT, not a constant: a short panel still divides down to a pitch the
        ///     header alone would overrun, and the stack would then overflow its own mask.
        ///     <para>
        ///         The allowance deliberately overshoots the block's real need rather than sitting exactly on it. The
        ///         slider's own rect is forced to the row's full height by the row group, so this figure only decides
        ///         the <see cref="LayoutElement" /> the group reads - and a clamp that is too tight is what held the
        ///         hit area near its floor and kept the track and the handle from growing with the row.
        ///     </para>
        /// </remarks>
        public static float ClampSliderHitHeight(RectTransform rowParent, float sliderHitAreaHeight,
            float sliderTrackVisualHeight, float sliderHandleVisualSize, float rowPitch)
        {
            var area = MeasureBodySliderRowsArea(rowParent);
            var pitch = rowPitch > 0f ? rowPitch : area.y / BodyVisibleRowCount;
            var allowance = pitch * RowBlockPitchShare;
            var scale = SliderVisualScale(pitch);

            // THE FLOOR IS THE TRACK AND THE HANDLE'S OWN ROOM, not a bare aiming minimum. Both scale with the row
            // (see <see cref="SliderVisualScale" />), and a hit area clamped under them would put the handle outside
            // the area that receives the drag.
            var floor = Mathf.Max(MinimumSliderHitHeight, Mathf.Max(sliderTrackVisualHeight, sliderHandleVisualSize) * scale);

            return Mathf.Clamp(sliderHitAreaHeight, floor, Mathf.Max(floor, allowance));
        }

        /// <summary>Floor for the hit area, matching the figure the interaction presentation itself will not go under.</summary>
        private const float MinimumSliderHitHeight = 18f;

        // ================================================================== slider visual scale
        //
        // THE CONTROL GROWS WITH THE ROW, BUT NOT ONE-FOR-ONE. A row a third taller can carry a thicker track and a
        // bigger handle, and leaving both at their reference size is what made the taller rows read as a thin line
        // floating in empty space. Scaling them by the full ratio is the opposite failure: at the pitch this now
        // produces the track would roughly double, and a 4-unit track is already the reference's own proportion of a
        // 65-unit pitch - doubling it stops reading as a track and starts reading as a bar.
        //
        // So the ratio is DAMPED and CAPPED. The cap is what keeps a very short panel from shrinking the control into
        // nothing, which the floor of 1 would otherwise allow once the pitch falls under the reference.

        /// <summary>Share of the row's growth that reaches the track and the handle.</summary>
        private const float SliderVisualGrowthShare = 0.6f;

        /// <summary>Bounds on the scale, so a mis-sized panel cannot collapse or explode the control.</summary>
        private const float MinSliderVisualScale = 1f;

        private const float MaxSliderVisualScale = 1.75f;

        /// <summary>
        ///     How much bigger than the reference's own track and handle a slider is drawn, from the resolved pitch.
        /// </summary>
        /// <remarks>
        ///     Derived from the pitch rather than from the row, because the pitch is the number that actually changed -
        ///     the row IS the pitch here, since the rows are laid edge to edge and the group's spacing is zero.
        /// </remarks>
        private static float SliderVisualScale(float rowPitch)
        {
            var pitch = Mathf.Max(MinimumRowHeight, rowPitch);
            var growth = pitch / ReferenceRowPitch;

            return Mathf.Clamp(1f + (growth - 1f) * SliderVisualGrowthShare, MinSliderVisualScale, MaxSliderVisualScale);
        }

        /// <summary>
        ///     The row's hit area, track and handle, each scaled for the pitch the live viewport produces.
        /// </summary>
        /// <remarks>
        ///     ONE CALL, SO THE THREE FIGURES CANNOT DISAGREE. The hit area is clamped against the pitch and the other
        ///     two are scaled from it, so resolving them separately - which is what the build and the deferred layout
        ///     pass each used to do - is how a panel ends up with a handle outside the area that takes the drag.
        /// </remarks>
        public static void ResolveSliderVisualSizes(RectTransform rowParent, float rowPitch,
            float sliderHitAreaHeight, float sliderTrackVisualHeight, float sliderHandleVisualSize,
            out float hitHeight, out float trackHeight, out float handleSize)
        {
            var scale = SliderVisualScale(rowPitch);

            trackHeight = sliderTrackVisualHeight * scale;
            handleSize = sliderHandleVisualSize * scale;
            hitHeight = ClampSliderHitHeight(rowParent, sliderHitAreaHeight, sliderTrackVisualHeight,
                sliderHandleVisualSize, rowPitch);
        }

        /// <summary>
        ///     Row height and inter-row spacing that make <see cref="BodyVisibleRowCount" /> rows fill the viewport.
        /// </summary>
        /// <remarks>
        ///     SIX ROWS PLUS EIGHT GAPS HAS TO COME BACK TO THE VIEWPORT HEIGHT, and the row height is therefore the
        ///     WHOLE pitch, gap included - not the block sitting inside it. The gap is what the row's own content
        ///     leaves empty at its foot, because a row is sized from its declared height and then lays its header and
        ///     its slider out INSIDE that height. Counting the gap a second time as group spacing costs about 9% of
        ///     the panel per row and the stack runs off the bottom of the plate.
        ///     <para>
        ///         THE DIVISOR IS THE VISIBLE COUNT, NOT THE CATALOG'S. Dividing by all nine rows is what sized the
        ///         list to fit the viewport exactly, and a list that fits its viewport cannot scroll - so the ninth row
        ///         was never reached by scrolling and every row paid for a ninth of the area whether it needed it or
        ///         not. Dividing by six leaves the remaining three rows below the fold, which is what the ScrollRect
        ///         and the permanent scrollbar are there to reveal.
        ///     </para>
        /// </remarks>
        public static void ResolveBodyRowPitch(RectTransform rowParent, out float rowHeight, out float rowSpacing)
        {
            var area = MeasureBodySliderRowsArea(rowParent);

            rowSpacing = 0f;
            rowHeight = Mathf.Max(MinimumRowHeight, area.y / BodyVisibleRowCount);
        }

        /// <summary>
        ///     Writes the reference's three columns into one control row's layout.
        /// </summary>
        /// <remarks>
        ///     SIZES, NOT POSITIONS. Both groups run with <c>childControlWidth</c>, so a child's rect is rebuilt from
        ///     its <see cref="LayoutElement" /> on every layout pass and any authored anchored position is thrown
        ///     away. Setting <c>flexibleWidth</c> to zero is the load-bearing part: left at 1 the label took the whole
        ///     header line and the slider the whole row, which is the full-width stretch this replaces.
        /// </remarks>
        public static void ApplyRowColumnLayout(RectTransform row, RectTransform headerRow, TMP_Text valueLabel, Slider slider)
        {
            if (row == null) return;

            var width = ResolveRowWidth(row);
            if (width < MinimumColumnWidth) return;

            // THE HEADER *IS* THE GLYPH COLUMN NOW, and the slider takes everything after it. There are no fractional
            // columns left inside the header: the caption that used to fill them is gone, so the header's own width is
            // the whole of what the glyph occupies.
            var glyphColumn = Mathf.Max(MinimumColumnWidth, width * SliderColumnStart);

            if (headerRow != null)
            {
                var label = FindDirectChildTmpText(headerRow, valueLabel);
                ApplyHeaderColumnLayout(headerRow, label, valueLabel);
                ConstrainWidth(headerRow, glyphColumn);
            }

            if (slider != null)
            {
                MakeFlexible(slider.transform as RectTransform);
                ClearScrollbar(slider.transform as RectTransform, width);
                SquareHandle(slider);

                // THE ART IS RE-APPLIED HERE, NOT ONLY WHERE THE SLIDER WAS CONFIGURED. These sliders outlive a
                // rebuild, and the ones that did came back wearing the track's art but a bare fill and handle - the
                // flat fallback tints - because the pass that puts the art on does not necessarily run again for an
                // object it did not create. This pass already walks every row, so putting it here is unconditional.
                CharacterCreatorUIFactory.ApplySliderArt(slider);
            }
        }

        /// <summary>
        ///     Pins a slider's handle to a square, so it cannot stretch with the row.
        /// </summary>
        /// <remarks>
        ///     THE ANCHORS CANNOT FIX THIS, and setting them anyway is what made this look repaired while the handle
        ///     stayed wrong. <c>Slider.UpdateVisuals</c> writes <c>anchorMin = Vector2.zero</c> and
        ///     <c>anchorMax = Vector2.one</c> and then overwrites ONLY the slider's own axis component, so a
        ///     horizontal slider's handle is always stretched from y 0 to y 1 - and it registers those anchors with a
        ///     <c>DrivenRectTransformTracker</c>, so any anchor written here is replaced on the next visual update.
        ///     Measured before this: a 12-unit handle drew 76 tall inside a 64-unit row.
        ///     <para>
        ///         SizeDelta IS NOT DRIVEN, and on a stretched axis the drawn height is the slide area's height PLUS
        ///         sizeDelta.y. So a square handle is that height subtracted from the side. The slide area's height is
        ///         only known once the row's layout has sized the slider, which is why this runs in the deferred row
        ///         pass rather than at build time.
        ///     </para>
        /// </remarks>
        private static void SquareHandle(Slider slider)
        {
            var handle = slider != null ? slider.handleRect : null;
            if (handle == null) return;

            // The x anchors are the handle's position along the track and are NOT stretched, so sizeDelta.x is the
            // handle's real width - which makes it the side to square up to.
            var side = handle.sizeDelta.x;
            if (side <= 0f) return;

            var area = handle.parent as RectTransform;
            var areaHeight = area != null ? area.rect.height : 0f;
            if (areaHeight <= 0f) return;

            // The height is the sprite's own proportion of the width, not the width - the art's knob is slightly
            // taller than it is wide, and squaring it would squash the art.
            var aspect = 1f;
            var image = handle.GetComponent<Image>();
            if (image != null && image.sprite != null && image.sprite.rect.width > 0f)
                aspect = image.sprite.rect.height / image.sprite.rect.width;

            handle.sizeDelta = new Vector2(side, side * aspect - areaHeight);
        }

        /// <summary>Gives a column a fixed width and no flex.</summary>
        private static void ConstrainWidth(RectTransform rect, float width)
        {
            if (rect == null) return;

            var element = rect.GetComponent<LayoutElement>();
            if (element == null) return;

            element.flexibleWidth = 0f;
            element.minWidth = width;
            element.preferredWidth = width;
        }

        /// <summary>Lets a child take whatever width is left over.</summary>
        /// <remarks>
        ///     THE SLIDER IS NO LONGER SIZED BY FRACTION. It used to be given an explicit width spanning 20% to 82% of
        ///     the row, because the readout had to be pinned to the right edge afterwards. With the readout gone the
        ///     simplest thing that cannot drift is to let the group hand the slider all the room the glyph column does
        ///     not use.
        /// </remarks>
        private static void MakeFlexible(RectTransform rect)
        {
            if (rect == null) return;

            var element = rect.GetComponent<LayoutElement>();
            if (element == null) return;

            element.flexibleWidth = 1f;
            element.minWidth = 0f;
            element.preferredWidth = 0f;
        }

        /// <summary>
        ///     Sizes the slider to the row less the glyph column and less the scrollbar's clearance.
        /// </summary>
        /// <remarks>
        ///     THIS REPLACES THE FLEXIBLE WIDTH RATHER THAN ADJUSTING IT. A flexible child is stretched by its group to
        ///     whatever is left over, which is precisely the full run that ended under the scrollbar - so the width has
        ///     to become a number the group honours instead. Clearing <c>minWidth</c> matters too: left at the row's own
        ///     width it would clamp the slider back to full size on a narrow panel.
        /// </remarks>
        private static void ClearScrollbar(RectTransform slider, float rowWidth)
        {
            if (slider == null) return;

            var element = slider.GetComponent<LayoutElement>();
            if (element == null) return;

            element.flexibleWidth = 0f;
            element.minWidth = 0f;
            element.preferredWidth = Mathf.Max(0f,
                rowWidth * (1f - SliderColumnStart - ScrollbarClearance));
        }

        /// <summary>
        ///     The width the row's columns are a fraction of, taken from the row or from its nearest sized ancestor.
        /// </summary>
        /// <remarks>
        ///     THE ROW'S OWN RECT IS OFTEN ZERO AT BUILD TIME, and that is the normal case rather than an edge case:
        ///     the runtime creates the rows and sizes them in the same pass, before any layout has run over them. A
        ///     row is stretched to its scroll content's width by a group on that content, so the content's rect is the
        ///     same number and it is usually already resolved - which makes it the right fallback, and the difference
        ///     between columns that land where the art puts them and a full-width stretch.
        /// </remarks>
        private static float ResolveRowWidth(RectTransform row)
        {
            if (row.rect.width >= MinimumColumnWidth) return row.rect.width;

            for (var parent = row.parent; parent != null; parent = parent.parent)
            {
                if (!(parent is RectTransform rect)) continue;
                if (rect.rect.width >= MinimumColumnWidth) return rect.rect.width;
            }

            return 0f;
        }

        /// <summary>
        ///     Places the header line's three columns explicitly and switches its layout group off.
        /// </summary>
        /// <remarks>
        ///     WHY THE GROUP IS DISABLED RATHER THAN FED BETTER SIZES. A horizontal group packs its children left in
        ///     sibling order, which puts the value readout beside the label in the middle of the row; the readout only
        ///     reaches the right edge if something flexible sits between them, and a spacer child is not reliable -
        ///     measured here, <c>SetSiblingIndex</c> on it reported the same index before and after every call and the
        ///     header came back in the order it started in. Fighting that is not worth it, because the reference's
        ///     header is not a flow layout at all: it is a label at a fixed left inset and a readout at the right edge.
        ///     So the header is placed the way the editor builder places it - anchors and offsets - and the group,
        ///     which would overwrite exactly those values, is switched off.
        ///     <para>
        ///         THE STALE SPACER IS REMOVED, not left ignore-layout. It is a child this class added in an earlier
        ///         revision, it draws nothing, and leaving dead objects in a prefab that ships is how a layout ends up
        ///         with children nobody can explain.
        ///     </para>
        /// </remarks>
        public static void ApplyHeaderColumnLayout(RectTransform headerRow, TMP_Text label, TMP_Text valueLabel)
        {
            if (headerRow == null) return;

            var width = headerRow.rect.width;
            if (width < MinimumColumnWidth) return;

            var layout = headerRow.GetComponent<HorizontalLayoutGroup>();
            if (layout != null) layout.enabled = false;

            RemoveChild(headerRow, HeaderSpacerName);

            // The label fills the header outright. The header is the glyph's column, and the glyph is centred inside
            // the label - so the label needs to BE the column rather than a fraction of it.
            Fill(label != null ? label.rectTransform : null);
            if (valueLabel != null) valueLabel.gameObject.SetActive(false);
        }

        /// <summary>Stretches a rect across its parent.</summary>
        private static void Fill(RectTransform rect)
        {
            if (rect == null) return;

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var element = rect.GetComponent<LayoutElement>();
            if (element != null)
            {
                element.flexibleWidth = 0f;
                element.minWidth = 0f;
                element.preferredWidth = 0f;
            }
        }

        /// <summary>
        ///     Pins a header child to a column, measured from the header's left edge in design units.
        /// </summary>
        /// <remarks>
        ///     A one-unit anchor span rather than a zero-width pivot, so the column is expressed as a start and a
        ///     width the way the reference measurements are - the same convention <c>CcUiFactory</c> uses in the
        ///     editor builder.
        /// </remarks>
        private static void PlaceColumn(RectTransform rect, float left, float columnWidth, float anchorY)
        {
            if (rect == null) return;

            var width = Mathf.Max(MinimumColumnWidth, columnWidth);
            rect.anchorMin = new Vector2(0f, anchorY);
            rect.anchorMax = new Vector2(0f, anchorY);
            rect.pivot = new Vector2(0f, 0f);
            rect.offsetMin = new Vector2(left, -HeaderLineHeight * 0.5f);
            rect.offsetMax = new Vector2(left + width, HeaderLineHeight * 0.5f);

            // The group is off, so ignoreLayout is not what is being relied on here - but a LayoutElement left
            // claiming a flexible width would re-stretch the column the moment anything re-enabled the group.
            var element = rect.GetComponent<LayoutElement>();
            if (element != null)
            {
                element.flexibleWidth = 0f;
                element.minWidth = width;
                element.preferredWidth = width;
            }
        }

        /// <summary>Removes a named direct child, in whichever mode the editor is in.</summary>
        private static void RemoveChild(RectTransform parent, string childName)
        {
            var child = parent.Find(childName);
            if (child == null) return;

            if (Application.isPlaying) UnityEngine.Object.Destroy(child.gameObject);
            else UnityEngine.Object.DestroyImmediate(child.gameObject);
        }

        /// <summary>
        ///     The first text in the header that is neither the value readout nor the spacer: the row's own label.
        /// </summary>
        /// <remarks>
        ///     Searched by exclusion rather than by name so this keeps working if a row is ever named differently -
        ///     the two objects to skip are the ones this class has just put there itself.
        /// </remarks>
        private static TMP_Text FindDirectChildTmpText(RectTransform headerRow, TMP_Text exclude)
        {
            for (var i = 0; i < headerRow.childCount; i++)
            {
                var child = headerRow.GetChild(i);
                if (child == null || child == exclude) continue;
                if (child.name == HeaderSpacerName) continue;

                var text = child.GetComponent<TMP_Text>();
                if (text != null) return text;
            }

            return null;
        }

        /// <summary>Pins one child to a fixed width so the layout group cannot stretch it.</summary>
        private static void ConstrainColumn(RectTransform rect, float width)
        {
            if (rect == null) return;

            var element = rect.GetComponent<LayoutElement>() ?? rect.gameObject.AddComponent<LayoutElement>();
            element.flexibleWidth = 0f;
            element.minWidth = width;
            element.preferredWidth = width;
        }

        /// <summary>
        ///     Sets a Body row's label to its name, with the row's glyph drawn beside it.
        /// </summary>
        /// <remarks>
        ///     IT HAS TO HAPPEN HERE RATHER THAN IN THE EDITOR BUILDER. The builder writes the same content into the
        ///     prefab, and the runtime build then sets every label from the catalog - so a prefab-only icon is
        ///     overwritten on the first frame and never appears.
        ///     <para>
        ///         The text is always rebuilt rather than appended to, which keeps a rebuild idempotent. A row whose
        ///         icon cannot be resolved - or a project with no bindings assigned - simply gets its name alone.
        ///     </para>
        /// </remarks>
        public static void ApplyRowLabel(RectTransform rowParent, string dnaName, string displayName,
            CharacterCreatorRowIcon[] icons)
        {
            if (rowParent == null || string.IsNullOrEmpty(dnaName)) return;

            var row = rowParent.Find(dnaName + "Row");
            var header = row != null ? row.Find("HeaderRow") : null;
            var label = header != null ? header.Find(dnaName + "RowLabel") as RectTransform : null;
            var text = label != null ? label.GetComponent<TMP_Text>() : null;
            if (text == null) return;

            var icon = RowIconFor(icons, dnaName);

            // THE NAME IS THE FALLBACK, NOT THE DEFAULT. Every row's art carries its own word pill, so where there IS
            // art the label stays empty and the sprite does the talking - drawing both would say the word twice.
            //     Where there is NO art the row writes its own name. That is not a nicety: this sheet draws no BELLY
            // tile, and a row whose glyph failed to bind would otherwise come out completely unlabelled, which reads
            // as a layout fault and costs more to chase than the two lines below cost to keep.
            text.text = icon != null ? string.Empty : displayName;
            text.richText = true;
            text.spriteAsset = null;

            ApplyRowIcon(label, dnaName, icon, text);
            HideValueReadout(header);
        }

        /// <summary>
        ///     Takes the numeric readout out of the row.
        /// </summary>
        /// <remarks>
        ///     HIDDEN RATHER THAN DELETED. The controller resolves these by name into a dictionary and writes each
        ///     value into them on every refresh; deleting the object would leave it writing into nothing, and the next
        ///     build would recreate it anyway. Switching it off is what survives a rebuild.
        /// </remarks>
        private static void HideValueReadout(Transform row)
        {
            if (row == null) return;

            for (var i = 0; i < row.childCount; i++)
            {
                var child = row.GetChild(i);
                if (!child.name.EndsWith("Value", StringComparison.Ordinal)) continue;

                child.gameObject.SetActive(false);
            }
        }

        /// <summary>The glyph bound to a control, or null when the row has none.</summary>
        private static Sprite RowIconFor(CharacterCreatorRowIcon[] icons, string dnaName)
        {
            if (icons == null) return null;

            foreach (var binding in icons)
                if (binding.dnaName == dnaName)
                    return binding.sprite;

            return null;
        }

        private static void ApplyRowIcon(RectTransform label, string dnaName, Sprite icon, TMP_Text text)
        {
            ApplyIcon(label, dnaName + "RowIcon", icon, RowIconSize, text);
        }

        /// <summary>
        ///     Draws a glyph inside a label at a given size, or clears the room it was taking.
        /// </summary>
        /// <remarks>
        ///     A CHILD IMAGE, NOT A SPRITE TAG IN THE TEXT. TextMeshPro renders a <c>&lt;sprite&gt;</c> glyph at the
        ///     sprite's own size no matter what scale the sprite asset records, so a 24px icon drew hundreds of units
        ///     wide and pushed the caption clean out of the row. An <c>Image</c> with an explicit size has no such rule
        ///     to get wrong.
        ///     <para>
        ///         THE ICON IS A CHILD OF THE LABEL, and the text is inset with TMP's own margin so the label's own
        ///         RectTransform is never touched. That matters: the label's left and right edges are two of the
        ///         columns the geometry probe asserts, and a sibling icon would change the width the header divides up.
        ///         Insetting through <c>margin</c> moves the text inside a rect whose bounds stay exactly where the
        ///         probe expects them.
        ///     </para>
        ///     <para>
        ///         THE CHILD NAME IS A PARAMETER so a body row and a tone row cannot collide. Both are laid out by the
        ///         same pass and both look their icon up by name on every rebuild, so a shared rule would have one of
        ///         them adopt the other's image after a single rebuild and look fine until something reordered it.
        ///     </para>
        /// </remarks>
        private static void ApplyIcon(RectTransform label, string childName, Sprite icon, float size, TMP_Text text)
        {
            var existing = label.Find(childName) as RectTransform;

            if (icon == null)
            {
                if (existing != null) DestroyNow(existing.gameObject);
                text.margin = Vector4.zero;
                return;
            }

            if (existing == null)
            {
                var go = new GameObject(childName, typeof(RectTransform), typeof(Image));
                existing = (RectTransform)go.transform;
                existing.SetParent(label, false);
            }

            // Centred in its column, because the column is now exactly the glyph's own - left-anchored would put it
            // against the column's edge with the margin on one side only.
            existing.anchorMin = new Vector2(0.5f, 0.5f);
            existing.anchorMax = new Vector2(0.5f, 0.5f);
            existing.pivot = new Vector2(0.5f, 0.5f);
            existing.anchoredPosition = Vector2.zero;
            existing.sizeDelta = new Vector2(size, size);

            var image = existing.GetComponent<Image>();
            image.sprite = icon;
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.enabled = true;

            text.margin = new Vector4(size, 0f, 0f, 0f);
        }

        private static void DestroyNow(GameObject go)
        {
            // Qualified, because this file now imports System for StringComparison and a bare Object is ambiguous.
            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
            else UnityEngine.Object.DestroyImmediate(go);
        }

        /// <summary>Removes a component, in whichever mode the editor is in.</summary>
        /// <remarks>
        ///     THE COMPONENT, NOT ITS GAMEOBJECT. Passing <c>component.gameObject</c> takes the whole row with it, and
        ///     the failure does not look like a layout problem at all - it surfaces one call later as a destroyed
        ///     RectTransform, which is a long way from the line that caused it.
        /// </remarks>
        private static void DestroyComponent(Component component)
        {
            if (component == null) return;

            if (Application.isPlaying) UnityEngine.Object.Destroy(component);
            else UnityEngine.Object.DestroyImmediate(component);
        }
    }
}
