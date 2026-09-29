using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Helper for assembling the Body tab in character creator.
    /// </summary>
    /// <remarks>
    ///     The row geometry that the reference's three columns and nine-row pitch depend on lives in
    ///     <c>CharacterCreatorBodyTabHelper.Rows.cs</c>, because it is the runtime - not the editor builder - that
    ///     decides it.
    /// </remarks>
    public static partial class CharacterCreatorBodyTabHelper
    {
        /// <summary>
        ///     The sprite asset the row labels tag their icons from, handed in by the controller for the duration of
        ///     one build.
        /// </summary>
        /// <remarks>
        ///     Held rather than threaded through every call: <see cref="EnsureTwoLineSliderControl" /> already takes
        ///     eight parameters, and the asset is the same for every row in a build. It is cleared by the next build,
        ///     so it can never refer to a previous one.
        /// </remarks>
        private static CharacterCreatorRowIcon[] _rowIcons;

        /// <summary>The scrollbar's track and handle tiles, shared with the scrollbar builder.</summary>
        private static Sprite _scrollbarTrack;

        private static Sprite _scrollbarHandle;

        public static void EnsureBodyTabUi(
            RectTransform bodyTabRoot,
            CharacterAppearanceCatalog optionCatalog,
            Dictionary<string, Slider> bodyControlSliders,
            Dictionary<string, TMP_Text> bodyControlValueLabels,
            float sliderHitAreaHeight,
            float sliderTrackVisualHeight,
            float sliderHandleVisualSize,
            float rowSpacing,
            CharacterCreatorRowIcon[] rowIcons,
            Sprite scrollbarTrack,
            Sprite scrollbarHandle,
            Action refreshAllBodyControlUi,
            Action rebindBodySliderEvents)
        {
            if (bodyTabRoot == null) return;

            // SET BEFORE ANYTHING IS BUILT. The scrollbar is constructed a few lines below, and it reads these - so
            // assigning them after the build leaves it with nulls and silently falls back to flat fills. That is
            // exactly what happened: the art was bound, the build ran, and the bar came out as it always had.
            _rowIcons = rowIcons;
            _scrollbarTrack = scrollbarTrack;
            _scrollbarHandle = scrollbarHandle;

            RemoveDeprecatedBodySelectorControls(bodyTabRoot);

            var bodySliderContent = EnsureBodySliderScrollContent(bodyTabRoot, rowSpacing, sliderHitAreaHeight, sliderTrackVisualHeight, sliderHandleVisualSize);
            if (bodySliderContent == null) return;

            RemoveLegacyBodyRowsOutsideScrollContent(bodyTabRoot, bodySliderContent, optionCatalog);

            bodyControlSliders.Clear();
            bodyControlValueLabels.Clear();

            // The pitch is resolved once, from the live viewport, and shared by every row: the six rows that fill the
            // viewport plus their gaps have to add up to exactly the room the viewport gives them, and that is only
            // guaranteed if the row height and the group's spacing come from the same split of the same number.
            //
            // The remaining three rows are deliberately past the foot of the viewport - that is what makes the list
            // scroll - so this is no longer a figure that fits the whole catalog on screen.
            ResolveBodyRowPitch(bodySliderContent, out var bodyRowHeight, out var bodyRowSpacing);
            ResolveSliderVisualSizes(bodySliderContent, bodyRowHeight + bodyRowSpacing, sliderHitAreaHeight,
                sliderTrackVisualHeight, sliderHandleVisualSize,
                out var bodyRowHitHeight, out var bodySliderTrackHeight, out var bodySliderHandleSize);

            var bodyContentLayout = bodySliderContent.GetComponent<VerticalLayoutGroup>();
            if (bodyContentLayout != null) bodyContentLayout.spacing = bodyRowSpacing;

            if (optionCatalog != null)
                foreach (var definition in optionCatalog.dnaControls)
                {
                    EnsureTwoLineSliderControl(
                        bodySliderContent,
                        definition.dnaName + "Row",
                        definition.displayName,
                        bodyRowHeight,
                        bodyRowHitHeight,
                        sliderTrackVisualHeight,
                        sliderHandleVisualSize,
                        bodyRowSpacing,
                        out var slider,
                        out var valueLabel);

                    ApplyRowLabel(bodySliderContent, definition.dnaName, definition.displayName, _rowIcons);
                    if (slider != null) bodyControlSliders[definition.dnaName] = slider;

                    if (valueLabel != null) bodyControlValueLabels[definition.dnaName] = valueLabel;
                }

            refreshAllBodyControlUi?.Invoke();
            rebindBodySliderEvents?.Invoke();

            // The rows have never been through a layout pass at this point, so their widths are still zero and the
            // columns cannot be placed yet. The pass attached here repeats the placement once there is a width to
            // measure, and removes itself when it is done. It carries the raw slider figures rather than the resolved
            // ones because IT re-resolves the pitch and the visual scale against the settled viewport - handing it the
            // build's numbers would undo exactly the correction it exists to make.
            CharacterCreatorBodyRowLayoutPass.Schedule(bodySliderContent, sliderHitAreaHeight,
                sliderTrackVisualHeight, sliderHandleVisualSize);
        }

        /// <summary>
        ///     Re-resolves the row pitch against the content's live height and writes it back onto the rows.
        /// </summary>
        /// <remarks>
        ///     THE SECOND HALF OF THE PITCH, and it has to run after a layout for the same reason the columns do. The
        ///     build resolves the pitch from the viewport as it measures at build time, and at build time the panel's
        ///     content has not been through a layout pass - so the pitch comes from a stale height and the rows
        ///     overflow the plate.
        ///     <para>
        ///         THE SLIDER'S VISUALS COME WITH IT. Track thickness and handle size are scaled from the same pitch, so
        ///         they have to be re-applied wherever the pitch is - otherwise the settled rows are taller and their
        ///         sliders still carry the build's stale sizes, which reads as a thin line adrift in a deep row.
        ///     </para>
        /// </remarks>
        public static void ApplyRowPitch(RectTransform bodySliderContent, float sliderHitAreaHeight,
            float sliderTrackVisualHeight, float sliderHandleVisualSize)
        {
            if (bodySliderContent == null) return;

            ResolveBodyRowPitch(bodySliderContent, out var rowHeight, out var rowSpacing);

            var contentLayout = bodySliderContent.GetComponent<VerticalLayoutGroup>();
            if (contentLayout != null) contentLayout.spacing = rowSpacing;

            ResolveSliderVisualSizes(bodySliderContent, rowHeight + rowSpacing, sliderHitAreaHeight,
                sliderTrackVisualHeight, sliderHandleVisualSize,
                out var hitHeight, out var trackHeight, out var handleSize);

            for (var i = 0; i < bodySliderContent.childCount; i++)
            {
                var row = bodySliderContent.GetChild(i) as RectTransform;
                if (row == null) continue;
                if (!row.name.EndsWith("Row", StringComparison.Ordinal)) continue;

                var slider = FindRowSlider(row);
                if (slider == null) continue;

                SetRowHeight(row, slider, rowHeight, hitHeight);
                CharacterCreatorUIFactory.ConfigureSliderInteractionPresentation(slider, hitHeight, trackHeight,
                    handleSize);

                // LAST, AND IT IS THE ONE THAT ACTUALLY HOLDS. Everything above is a one-shot write, and the Slider
                // re-derives both the handle's anchors and the fill area from its own rect on every later value
                // change - so the controller's refresh, which runs after this, would otherwise take it all back.
                CharacterCreatorSliderVisuals.Attach(slider, row);
            }
        }

        /// <summary>Writes a row's own height and its slider's, which are the two numbers the pitch decides.</summary>
        private static void SetRowHeight(RectTransform row, Slider slider, float rowHeight, float hitHeight)
        {
            var controlLayout = row.GetComponent<LayoutElement>();
            if (controlLayout != null)
            {
                // THE ROW'S HEIGHT IS ITS OWN NOW. It used to be the larger of the row height and the two stacked
                // lines' combined need, because the header and the slider shared the row vertically. On one line there
                // is nothing to add up, and forcing a minimum here would push the rows past the pitch and out of the
                // viewport - the exact failure the sum used to cause.
                controlLayout.minHeight = rowHeight;
                controlLayout.preferredHeight = rowHeight;
            }

            var sliderLayout = slider.GetComponent<LayoutElement>();
            if (sliderLayout == null) return;

            sliderLayout.minHeight = hitHeight;
            sliderLayout.preferredHeight = hitHeight;
        }

        /// <summary>
        ///     Places the row columns now, on rows that have already been laid out, and reports how many it reached.
        /// </summary>
        /// <remarks>
        ///     Idempotent and derived entirely from measured rects, so it is safe to call after any build or rebuild.
        ///     The build cannot do this for itself: it creates the rows and sizes them in the same pass, and a row that
        ///     has never been laid out has a width of zero to take a fraction of.
        /// </remarks>
        public static int ApplyRowColumns(RectTransform bodySliderContent)
        {
            if (bodySliderContent == null) return 0;

            var applied = 0;
            for (var i = 0; i < bodySliderContent.childCount; i++)
            {
                var row = bodySliderContent.GetChild(i) as RectTransform;
                if (row == null) continue;
                if (!row.name.EndsWith("Row", StringComparison.Ordinal)) continue;
                if (FindRowSlider(row) == null) continue;

                var headerRow = row.Find("HeaderRow") as RectTransform;
                ApplyRowColumnLayout(row, headerRow, FindRowValueLabel(row), FindRowSlider(row));
                applied++;
            }

            return applied;
        }

        /// <summary>The row's slider, which the runtime names "<c>&lt;rowName&gt;Slider</c>".</summary>
        public static Slider FindRowSlider(RectTransform row)
        {
            if (row == null) return null;

            for (var i = 0; i < row.childCount; i++)
            {
                var child = row.GetChild(i);
                if (child.name != row.name + "Slider") continue;

                return child.GetComponent<Slider>();
            }

            return null;
        }

        /// <summary>The row's readout, which the runtime names "<c>&lt;rowName&gt;Value</c>" under the header line.</summary>
        public static TMP_Text FindRowValueLabel(RectTransform row)
        {
            if (row == null) return null;

            var header = row.Find("HeaderRow");
            if (header == null) return null;

            var named = header.Find(row.name + "Value");
            return named != null ? named.GetComponent<TMP_Text>() : null;
        }

        public static void RemoveDeprecatedBodySelectorControls(RectTransform bodyTabRoot)
        {
            if (bodyTabRoot == null) return;

            string[] deprecatedNames =
            {
                "BodyControlSelectorRow",
                "BodyControlSliderRow",
                "BodySelector",
                "RaceSelector",
                "GenderRow"
            };

            for (var index = 0; index < deprecatedNames.Length; index++)
            {
                var legacyRow = CharacterCreatorUIFactory.FindChildRectTransform(bodyTabRoot, deprecatedNames[index]);
                if (legacyRow != null)
                {
                    if (Application.isPlaying)
                        UnityEngine.Object.Destroy(legacyRow.gameObject);
                    else
                        UnityEngine.Object.DestroyImmediate(legacyRow.gameObject);
                }
            }
        }

        public static RectTransform EnsureBodySliderScrollContent(
            RectTransform bodyTabRoot, 
            float rowSpacing,
            float sliderHitAreaHeight,
            float sliderTrackVisualHeight,
            float sliderHandleVisualSize)
        {
            if (bodyTabRoot == null) return null;

            var sliderScrollArea = CharacterCreatorUIFactory.FindChildRectTransform(bodyTabRoot, "SliderScrollArea");
            if (sliderScrollArea == null || sliderScrollArea.parent != bodyTabRoot)
                sliderScrollArea = CharacterCreatorUIFactory.CreateRectTransform("SliderScrollArea", bodyTabRoot);

            sliderScrollArea.anchorMin = Vector2.zero;
            sliderScrollArea.anchorMax = Vector2.one;
            sliderScrollArea.offsetMin = Vector2.zero;
            sliderScrollArea.offsetMax = Vector2.zero;

            var sliderAreaLayout = sliderScrollArea.GetComponent<LayoutElement>() ??
                                   sliderScrollArea.gameObject.AddComponent<LayoutElement>();
            sliderAreaLayout.ignoreLayout = false;
            sliderAreaLayout.minHeight = 120f;
            sliderAreaLayout.preferredHeight = 0f;
            sliderAreaLayout.flexibleHeight = 1f;
            sliderAreaLayout.flexibleWidth = 1f;

            var sliderAreaImage = sliderScrollArea.GetComponent<Image>() ??
                                  sliderScrollArea.gameObject.AddComponent<Image>();
            sliderAreaImage.sprite = CharacterCreatorUIFactory.GetSolidSprite();
            sliderAreaImage.type = Image.Type.Sliced;
            sliderAreaImage.color = new Color(1f, 1f, 1f, 0.001f);
            sliderAreaImage.raycastTarget = true;

            var bodyScrollRect = sliderScrollArea.GetComponent<ScrollRect>() ??
                                 sliderScrollArea.gameObject.AddComponent<ScrollRect>();
            bodyScrollRect.horizontal = false;
            bodyScrollRect.vertical = true;
            bodyScrollRect.inertia = true;
            bodyScrollRect.movementType = ScrollRect.MovementType.Clamped;
            bodyScrollRect.scrollSensitivity = 24f;

            var viewport = CharacterCreatorUIFactory.EnsureDirectChildRectTransform(sliderScrollArea, "Viewport");
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(2f, 2f);
            viewport.offsetMax = new Vector2(-2f, -2f);

            var viewportImage = viewport.GetComponent<Image>() ?? viewport.gameObject.AddComponent<Image>();
            viewportImage.sprite = CharacterCreatorUIFactory.GetSolidSprite();
            viewportImage.type = Image.Type.Sliced;
            viewportImage.color = new Color(1f, 1f, 1f, 0.001f);
            viewportImage.raycastTarget = true;

            if (viewport.GetComponent<RectMask2D>() == null) viewport.gameObject.AddComponent<RectMask2D>();

            var content = CharacterCreatorUIFactory.EnsureDirectChildRectTransform(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;

            var contentLayout = content.GetComponent<VerticalLayoutGroup>() ??
                                content.gameObject.AddComponent<VerticalLayoutGroup>();
            contentLayout.padding = new RectOffset(0, 0, 2, 0);
            contentLayout.spacing = Mathf.Max(2f, rowSpacing);
            contentLayout.childAlignment = TextAnchor.UpperCenter;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;

            var contentSizeFitter = content.GetComponent<ContentSizeFitter>() ??
                                    content.gameObject.AddComponent<ContentSizeFitter>();
            contentSizeFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            contentSizeFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            bodyScrollRect.viewport = viewport;
            bodyScrollRect.content = content;

            EnsureBodySliderVerticalScrollbar(sliderScrollArea, viewport, bodyScrollRect);

            return content;
        }

        public static void EnsureBodySliderVerticalScrollbar(
            RectTransform sliderScrollArea, 
            RectTransform viewport,
            ScrollRect bodyScrollRect)
        {
            if (sliderScrollArea == null || viewport == null || bodyScrollRect == null) return;

            // THE BAR IS THE ATLAS TILE'S OWN 27 WIDTH, AND THE HANDLE IS THE WHOLE OF IT.
            //
            // This is the character-creator icons atlas's scrollbar: a dark rounded bar with a chevron at each end and
            // a pale thumb between rails down the sides. The extractor writes the tile whole AND cuts the thumb's rows
            // out of it, so both pieces are 27 wide - the handle carries its own rails, which is what makes it read as
            // a thumb rather than a bare stripe, and it is drawn at the bar's full width so those rails are not
            // squashed into it.
            const float scrollbarWidth = 27f;
            const float handleWidth = 27f;
            const float scrollbarInsetFromEdge = 2f;
            const float viewportEdge = 2f;

            // THE BAR STOPS SHORT OF THE PLATE'S OWN TRIM, top and bottom.
            //
            // The scroll area is a little taller than the dark panel it sits in - measured, its viewport runs to y 836
            // while the gold banner across the foot of the plate starts at y 814 - so a bar that filled the viewport
            // put its arrow plates on top of the gold at both ends. It is drawn after the frame, so it is not hidden
            // there; it sits on it, which is what it looked like.
            //
            // The art is fitted with its aspect preserved, so once the box is this much shorter than it is wide the
            // height is what binds and the inset translates straight into where the art lands - which is why the figure
            // is the gap plus the overlap and not just the overlap. Measured after: the art's foot at y 802 against
            // trim at 813, with ten pixels of clear plate between them.
            const float scrollbarVerticalInset = 36f;

            var handleInset = (scrollbarWidth - handleWidth) * 0.5f;
            var viewportRightInset = scrollbarWidth + scrollbarInsetFromEdge + viewportEdge;

            viewport.offsetMin = new Vector2(viewportEdge, viewportEdge);
            viewport.offsetMax = new Vector2(-viewportRightInset, -viewportEdge);

            var scrollbarRect = sliderScrollArea.Find("ScrollbarVertical") as RectTransform;
            if (scrollbarRect == null)
            {
                GameObject scrollbarGo = new("ScrollbarVertical", typeof(RectTransform));
                scrollbarRect = scrollbarGo.GetComponent<RectTransform>();
                scrollbarRect.SetParent(sliderScrollArea, false);
            }

            scrollbarRect.SetAsLastSibling();
            scrollbarRect.anchorMin = new Vector2(1f, 0f);
            scrollbarRect.anchorMax = new Vector2(1f, 1f);
            scrollbarRect.pivot = new Vector2(1f, 0.5f);
            scrollbarRect.sizeDelta = new Vector2(scrollbarWidth, 0f);
            scrollbarRect.anchoredPosition = Vector2.zero;
            scrollbarRect.offsetMin = new Vector2(-scrollbarWidth - scrollbarInsetFromEdge, scrollbarVerticalInset);
            scrollbarRect.offsetMax = new Vector2(-scrollbarInsetFromEdge, -scrollbarVerticalInset);

            var trackImage = scrollbarRect.GetComponent<Image>() ?? scrollbarRect.gameObject.AddComponent<Image>();
            trackImage.sprite = _scrollbarTrack != null ? _scrollbarTrack : CharacterCreatorUIFactory.GetSolidSprite();

            // SLICED, WITH A VERTICAL BORDER FROM THE EXTRACTOR. The tile is drawn at its own 27 width and stretched
            // down the bar, so the only thing that can distort is the height - and the chevrons at its ends are what
            // would. The extractor sets a 26-row border top and bottom for exactly that, which holds the chevrons at
            // their drawn size and leaves the flat channel between them to stretch. The sliced fallback below is the
            // same code path with no art and no border, which is harmless for a flat fill.
            trackImage.type = Image.Type.Sliced;
            trackImage.preserveAspect = false;
            // THE ART IS COLOURED, SO IT IS SHOWN AS DRAWN. The flat fill only comes back when there is no art.
            trackImage.color = _scrollbarTrack != null ? Color.white : new Color(0.22f, 0.20f, 0.18f, 0.98f);
            trackImage.raycastTarget = true;

            var scrollbar = scrollbarRect.GetComponent<Scrollbar>() ??
                            scrollbarRect.gameObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.size = 0.25f;

            var slidingArea = CharacterCreatorUIFactory.EnsureDirectChildRectTransform(scrollbarRect, "Sliding Area");

            // THE THUMB MUST NOT TRAVEL UNDER THE CHEVRONS, BUT THEY ARE SMALLER THAN THEY LOOK.
            //
            // The sliding area is what bounds the handle's travel, so it is inset past the chevron at each end. The
            // mistake worth recording: the first version inset it by the TILE's proportion - 26 rows of 151, so 17% of
            // the bar - on the reasoning that the chevrons are 17% of the art. They are not 17% of the BAR. The track
            // is 9-sliced, so those 26 rows draw 26 units tall however long the bar is, and insetting by the proportion
            // reserved nearly twice the room they take: at a 544-unit bar it cost the thumb about 60 units of travel,
            // which is a third of it. A length, not a share.
            const float ScrollbarChevronInset = 26f;

            slidingArea.anchorMin = Vector2.zero;
            slidingArea.anchorMax = Vector2.one;
            slidingArea.offsetMin = new Vector2(handleInset, ScrollbarChevronInset);
            slidingArea.offsetMax = new Vector2(-handleInset, -ScrollbarChevronInset);

            var handleRect = CharacterCreatorUIFactory.EnsureDirectChildRectTransform(slidingArea, "Handle");
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.offsetMin = Vector2.zero;
            handleRect.offsetMax = Vector2.zero;

            var handleImage = handleRect.GetComponent<Image>() ?? handleRect.gameObject.AddComponent<Image>();
            handleImage.sprite = _scrollbarHandle != null ? _scrollbarHandle : CharacterCreatorUIFactory.GetSolidSprite();
            handleImage.type = Image.Type.Sliced;
            // SHOWN AS DRAWN. This handle is the atlas tile's own pale thumb, complete with the dark rails down its
            // sides, so it is the whole width of the bar and needs no tint - the gold that used to be applied here
            // belonged to the ornate scrollbar that this replaced.
            handleImage.color = _scrollbarHandle != null ? Color.white : new Color(0.74f, 0.68f, 0.58f, 1f);

            scrollbar.handleRect = handleRect;
            scrollbar.targetGraphic = handleImage;

            bodyScrollRect.verticalScrollbar = scrollbar;
            bodyScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            bodyScrollRect.verticalScrollbarSpacing = 2f;
        }

        public static void RemoveLegacyBodyRowsOutsideScrollContent(
            RectTransform bodyTabRoot, 
            RectTransform bodySliderContent,
            CharacterAppearanceCatalog optionCatalog)
        {
            if (bodyTabRoot == null || bodySliderContent == null) return;

            HashSet<string> bodyRowNames = new(StringComparer.Ordinal);

            if (optionCatalog != null)
                foreach (var definition in optionCatalog.dnaControls)
                    bodyRowNames.Add(definition.dnaName + "Row");

            var descendants = bodyTabRoot.GetComponentsInChildren<RectTransform>(true);
            for (var index = descendants.Length - 1; index >= 0; index--)
            {
                var candidate = descendants[index];
                if (candidate == null || candidate == bodyTabRoot) continue;

                if (candidate == bodySliderContent || candidate.IsChildOf(bodySliderContent)) continue;

                if (!bodyRowNames.Contains(candidate.name)) continue;

                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(candidate.gameObject);
                else
                    UnityEngine.Object.DestroyImmediate(candidate.gameObject);
            }
        }

        /// <summary>The height a tone row is authored with, and the figure its glyph is sized against.</summary>
        public const float ToneRowHeight = 56f;

        /// <summary>The glyph a tone row draws in place of its caption, in design units.</summary>
        /// <remarks>
        ///     SIZED AGAINST THE ROW, NOT AGAINST THE BODY ROWS' 104. A tone row is 56 tall, so a body row's glyph
        ///     would be nearly twice the row's height: the layout group would squash it to fit while the glyph column
        ///     still reserved the wider box, which reads as a cramped icon in a wide empty column. This leaves the
        ///     row's own air above and below the glyph.
        /// </remarks>
        public const float ToneRowIconSize = 44f;

        public static void CreateToneRow(
            RectTransform parent,
            string rowName,
            string displayName,
            Sprite icon,
            float sliderHitAreaHeight,
            float sliderTrackVisualHeight,
            float sliderHandleVisualSize,
            float rowSpacing,
            out Slider slider,
            out TMP_Text valueLabel,
            Action<float> callback)
        {
            EnsureTwoLineSliderControl(
                parent,
                rowName,
                displayName,
                ToneRowHeight,
                sliderHitAreaHeight,
                sliderTrackVisualHeight,
                sliderHandleVisualSize,
                rowSpacing,
                out slider,
                out valueLabel);

            ApplyToneRowIcon(parent, rowName, displayName, icon);

            if (slider == null) return;

            slider.onValueChanged.RemoveAllListeners();
            slider.onValueChanged.AddListener(value => callback?.Invoke(value));

            // THE CONTROL IS KEPT SQUARE BY A COMPONENT, NOT BY THE PASS THAT PLACES THE COLUMNS.
            //
            // Slider.UpdateVisuals re-derives the handle from the slide area on EVERY value change, so a handle the
            // column pass squared comes back stretched the moment the row is touched - and a tone slider is touched
            // for as long as the player drags it. Attaching here is what makes the squaring survive that, and it is
            // the same component the body rows rely on, for the same reason.
            var row = parent != null ? parent.Find(rowName) as RectTransform : null;
            CharacterCreatorSliderVisuals.Attach(slider, row);
        }

        /// <summary>
        ///     Puts a tone row's glyph where its caption was, or leaves the caption alone when there is no glyph.
        /// </summary>
        /// <remarks>
        ///     THE CAPTION IS THE FALLBACK. Where the sheet supplies a glyph the words are dropped, because the art is
        ///     the label; where it does not, the row keeps its name rather than becoming an unlabelled slider. Both
        ///     cases have to survive a rebuild, so the text is always written rather than only cleared.
        /// </remarks>
        private static void ApplyToneRowIcon(RectTransform parent, string rowName, string displayName, Sprite icon)
        {
            var row = parent != null ? parent.Find(rowName) as RectTransform : null;
            var header = row != null ? row.Find("HeaderRow") as RectTransform : null;
            var label = header != null ? header.Find(rowName + "Label") as RectTransform : null;
            var text = label != null ? label.GetComponent<TMP_Text>() : null;
            if (text == null) return;

            text.text = icon != null ? string.Empty : displayName;
            text.spriteAsset = null;

            ApplyIcon(label, rowName + "Icon", icon, ToneRowIconSize, text);
        }

        public static void EnsureTwoLineSliderControl(
            RectTransform parent,
            string controlRootName,
            string displayName,
            float preferredHeight,
            float sliderHitAreaHeight,
            float sliderTrackVisualHeight,
            float sliderHandleVisualSize,
            float rowSpacing,
            out Slider slider,
            out TMP_Text valueLabel)
        {
            slider = null;
            valueLabel = null;

            if (parent == null) return;

            var controlRoot = CharacterCreatorUIFactory.EnsureDirectChildRectTransform(parent, controlRootName);
            PrepareTwoLineSliderControlContainer(controlRoot, preferredHeight);
            var labelName = controlRootName + "Label";
            var sliderName = controlRootName + "Slider";
            var valueName = controlRootName + "Value";

            var headerRow = controlRoot.Find("HeaderRow") as RectTransform;
            if (headerRow == null)
            {
                ClearChildren(controlRoot);
                headerRow = CharacterCreatorUIFactory.CreateRow(controlRoot, "HeaderRow", 22f, rowSpacing);
            }

            var headerRowLayout = headerRow.GetComponent<HorizontalLayoutGroup>();
            if (headerRowLayout != null)
            {
                headerRowLayout.spacing = Mathf.Max(4f, rowSpacing * 0.5f);
                headerRowLayout.childAlignment = TextAnchor.MiddleLeft;
                headerRowLayout.childControlWidth = true;
                headerRowLayout.childControlHeight = true;
                headerRowLayout.childForceExpandWidth = false;
                headerRowLayout.childForceExpandHeight = false;
            }

            var headerLayoutElement = headerRow.GetComponent<LayoutElement>();
            if (headerLayoutElement != null)
            {
                headerLayoutElement.minWidth = 0f;
                headerLayoutElement.preferredWidth = 0f;
                headerLayoutElement.flexibleWidth = 1f;
            }

            var headerLabel = GetDirectChildComponent<TMP_Text>(headerRow, labelName) ??
                              CharacterCreatorUIFactory.CreateLabel(headerRow, labelName, displayName, 14f, FontStyles.Normal);
            headerLabel.text = displayName;

            // The label is a FIXED column, not a flexible one, and it is the flexible flag that matters: the header
            // line is a HorizontalLayoutGroup with childControlWidth, so a label left at flexibleWidth 1 swallows the
            // whole line and pushes the value readout off the right edge. The widths themselves come from
            // ApplyRowColumnLayout once the row has a measured width.
            var headerLabelLayout = LayoutElementFor(headerLabel.rectTransform);
            if (headerLabelLayout != null)
            {
                headerLabelLayout.flexibleWidth = 0f;
                headerLabelLayout.minWidth = 0f;
                headerLabelLayout.preferredWidth = 0f;
            }

            valueLabel = GetDirectChildComponent<TMP_Text>(headerRow, valueName) ??
                         CharacterCreatorUIFactory.CreateLabel(headerRow, valueName, "0.50", 13f, FontStyles.Bold, 44f);
            valueLabel.alignment = TextAlignmentOptions.MidlineRight;
            valueLabel.textWrappingMode = TextWrappingModes.NoWrap;
            valueLabel.overflowMode = TextOverflowModes.Truncate;

            var valueLabelLayout = valueLabel.GetComponent<LayoutElement>();
            if (valueLabelLayout != null)
            {
                valueLabelLayout.minWidth = 40f;
                valueLabelLayout.preferredWidth = 44f;
                valueLabelLayout.flexibleWidth = 0f;
            }

            slider = GetDirectChildComponent<Slider>(controlRoot, sliderName) ??
                     CharacterCreatorUIFactory.CreateSlider(controlRoot, sliderName, sliderHitAreaHeight, sliderTrackVisualHeight, sliderHandleVisualSize);
            CharacterCreatorUIFactory.ConfigureSliderInteractionPresentation(slider, sliderHitAreaHeight, sliderTrackVisualHeight, sliderHandleVisualSize);

            var sliderLayout = slider.gameObject.GetComponent<LayoutElement>() ??
                               slider.gameObject.AddComponent<LayoutElement>();
            sliderLayout.flexibleWidth = 0f;
            sliderLayout.minWidth = 0f;
            sliderLayout.preferredWidth = 0f;
            var hitHeight = Mathf.Max(18f, sliderHitAreaHeight);
            sliderLayout.minHeight = hitHeight;
            sliderLayout.preferredHeight = hitHeight;

            // The columns are written last, because they size the slider and the value readout that the two blocks
            // above have just created, and because they are the values the layout groups actually read.
            ApplyRowColumnLayout(controlRoot, headerRow, valueLabel, slider);

            var controlLayout = controlRoot.GetComponent<LayoutElement>();
            if (controlLayout != null)
            {
                // THE PITCH, AND NOTHING MORE. This used to add the header line to the slider's hit area, because the
                // two were stacked and the row had to be tall enough for both. On one line there is nothing to add
                // up: the glyph and the slider sit side by side inside the row, and their heights are the row's own.
                //
                // The sum is what made the rows 87 units against a 64-unit pitch, so nine of them came to 789 inside a
                // 576-unit viewport and the list scrolled for no reason. Nine rows plus their gaps have to fit the
                // viewport exactly - that is the whole point of resolving the pitch from it.
                controlLayout.minHeight = preferredHeight;
                controlLayout.preferredHeight = preferredHeight;
            }
        }

        private static T GetDirectChildComponent<T>(Transform parent, string childName) where T : Component
        {
            if (parent == null || string.IsNullOrWhiteSpace(childName)) return null;

            var child = parent.Find(childName);
            return child != null ? child.GetComponent<T>() : null;
        }

        /// <summary>Fetches or adds a rect's <see cref="LayoutElement" />, which the row's groups size children from.</summary>
        private static LayoutElement LayoutElementFor(RectTransform rect)
        {
            if (rect == null) return null;

            return rect.GetComponent<LayoutElement>() ?? rect.gameObject.AddComponent<LayoutElement>();
        }

        public static void PrepareTwoLineSliderControlContainer(RectTransform controlRoot, float preferredHeight)
        {
            if (controlRoot == null) return;

            // ONE LINE, NOT TWO. The row used to stack a header line above its slider, because the header carried a
            // caption and a readout; both are gone, and the only thing left in it is the glyph. Side by side, the glyph
            // takes the row's whole height instead of the header's share of it, which is most of what limits its size -
            // and the slider gains the height the header was using.
            //
            // The old group is DESTROYED rather than disabled: a row is reused across rebuilds, and a disabled
            // VerticalLayoutGroup left on the object would come back the moment anything re-enabled it.
            var vertical = controlRoot.GetComponent<VerticalLayoutGroup>();
            if (vertical != null) DestroyComponent(vertical);

            var layout = controlRoot.GetComponent<HorizontalLayoutGroup>() ??
                         controlRoot.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 0f;
            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;

            // WIDTH IS NOT FORCED, HEIGHT IS. childForceExpandWidth raises EVERY child's flexible width to at least 1,
            // which would make the glyph's column flexible alongside the slider and let the two split the row between
            // them - the flag that has to stay off. Height is the opposite case: both children want the row's full
            // height and neither has an opinion of its own, so forcing it is what fills the row.
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;

            var layoutElement = controlRoot.GetComponent<LayoutElement>() ??
                                controlRoot.gameObject.AddComponent<LayoutElement>();
            layoutElement.preferredHeight = preferredHeight;
            layoutElement.minHeight = preferredHeight;
            layoutElement.flexibleWidth = 1f;
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;

            for (var i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(child.gameObject);
                else
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
        }
    }
}
