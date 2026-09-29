using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Factory for creating character creation UI primitives (rows, labels, sliders, buttons).
    /// </summary>
    public static class CharacterCreatorUIFactory
    {
        /// <summary>
        ///     The shared flat fill. Delegates so every comparison against it stays valid - see
        ///     <see cref="CharacterCreatorSurface" />.
        /// </summary>
        public static Sprite GetSolidSprite()
        {
            return CharacterCreatorSurface.Solid;
        }

        public static RectTransform CreateRectTransform(string objectName, Transform parent)
        {
            GameObject gameObject = new(objectName, typeof(RectTransform));
            var rectTransform = gameObject.GetComponent<RectTransform>();
            rectTransform.SetParent(parent, false);
            rectTransform.localScale = Vector3.one;
            rectTransform.localRotation = Quaternion.identity;
            return rectTransform;
        }

        public static RectTransform EnsureDirectChildRectTransform(Transform parent, string childName)
        {
            if (parent == null || string.IsNullOrWhiteSpace(childName)) return null;

            var directChild = parent.Find(childName);
            if (directChild is RectTransform directRect) return directRect;

            return CreateRectTransform(childName, parent);
        }

        public static RectTransform FindChildRectTransform(Transform parent, string childName)
        {
            if (parent == null || string.IsNullOrWhiteSpace(childName)) return null;

            var direct = parent.Find(childName);
            if (direct != null) return direct as RectTransform;

            var descendants = parent.GetComponentsInChildren<Transform>(true);
            return descendants
                .FirstOrDefault(candidate =>
                    candidate != null &&
                    candidate != parent &&
                    string.Equals(candidate.name, childName, StringComparison.Ordinal)) as RectTransform;
        }

        public static T FindChildComponent<T>(Transform parent, string childName) where T : Component
        {
            var child = FindChildRectTransform(parent, childName);
            if (child == null) return null;

            var onSelf = child.GetComponent<T>();
            if (onSelf != null) return onSelf;

            return child.GetComponentInChildren<T>(true);
        }

        public static RectTransform EnsureTabRoot(RectTransform parent, string objectName)
        {
            var tabRoot = FindChildRectTransform(parent, objectName);
            if (tabRoot != null)
            {
                tabRoot.anchorMin = Vector2.zero;
                tabRoot.anchorMax = Vector2.one;
                tabRoot.offsetMin = Vector2.zero;
                tabRoot.offsetMax = Vector2.zero;
                StripTabRootLayoutElement(tabRoot);
                return tabRoot;
            }

            tabRoot = CreateRectTransform(objectName, parent);
            tabRoot.anchorMin = Vector2.zero;
            tabRoot.anchorMax = Vector2.one;
            tabRoot.offsetMin = Vector2.zero;
            tabRoot.offsetMax = Vector2.zero;

            var layout = tabRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(0, 0, 4, 0);
            layout.spacing = 6f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            return tabRoot;
        }

        public static void StripTabRootLayoutElement(RectTransform tabRoot)
        {
            if (tabRoot == null) return;

            var layoutElement = tabRoot.GetComponent<LayoutElement>();
            if (layoutElement == null) return;

            if (Application.isPlaying)
                UnityEngine.Object.Destroy(layoutElement);
            else
                UnityEngine.Object.DestroyImmediate(layoutElement);
        }

        public static RectTransform CreateRow(Transform parent, string rowName, float preferredHeight, float spacing)
        {
            var row = CreateRectTransform(rowName, parent);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;

            var layoutElement = row.gameObject.AddComponent<LayoutElement>();
            layoutElement.preferredHeight = preferredHeight;
            layoutElement.flexibleWidth = 1f;
            return row;
        }

        /// <summary>
        ///     Auto-size range given to every label this factory creates.
        /// </summary>
        /// <remarks>
        ///     A CODE-CREATED TMP COMPONENT CARRIES NO RANGE, AND THAT IS NOT A COSMETIC DETAIL. A
        ///     <c>TextMeshProUGUI</c> added from script arrives with <c>fontSizeMin = fontSizeMax = 0</c>, where the one
        ///     the editor's menu creates carries 18..72 - and with a zero ceiling TMP lays the text out at roughly a
        ///     TENTH of the size asked for. Measured: the caption "Eye Tone" at fontSize 13 came out 5.5 units wide and
        ///     1.5 tall, which is invisible rather than small, while the same label at 130 measured 55.3 x 14.5. Every
        ///     runtime-built caption in this panel is created here, which is why they were all affected at once.
        ///     <para>
        ///         AUTO-SIZING IS OFF, so these figures only have to be a non-degenerate range - the label still draws
        ///         at exactly the size its caller asks for.
        ///     </para>
        /// </remarks>
        private const float DefaultFontSizeMin = 18f;

        private const float DefaultFontSizeMax = 72f;

        public static TMP_Text CreateLabel(
            Transform parent,
            string objectName,
            string value,
            float fontSize,
            FontStyles fontStyle,
            float preferredWidth = -1f)
        {
            var labelRect = CreateRectTransform(objectName, parent);
            TMP_Text text = labelRect.gameObject.AddComponent<TextMeshProUGUI>();
            text.fontSizeMin = Mathf.Min(fontSize, DefaultFontSizeMin);
            text.fontSizeMax = DefaultFontSizeMax;
            text.text = value;
            text.fontSize = fontSize;
            text.fontStyle = fontStyle;
            text.color = new Color(0.95f, 0.90f, 0.78f, 1f);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate;

            var layout = labelRect.gameObject.AddComponent<LayoutElement>();
            if (preferredWidth > 0f)
            {
                layout.preferredWidth = preferredWidth;
                layout.minWidth = Mathf.Min(preferredWidth, 56f);
            }
            else
            {
                layout.minWidth = 0f;
                layout.preferredWidth = 0f;
                layout.flexibleWidth = 1f;
            }

            return text;
        }

        public static Slider CreateSlider(Transform parent, string objectName, float hitAreaHeight, float trackHeight, float handleSize)
        {
            var sliderObject = DefaultControls.CreateSlider(new DefaultControls.Resources());
            sliderObject.name = objectName;
            sliderObject.transform.SetParent(parent, false);

            var slider = sliderObject.GetComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;

            var layout = sliderObject.GetComponent<LayoutElement>() ?? sliderObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = 1f;
            layout.minWidth = 0f;
            layout.preferredWidth = 0f;

            var sliderRect = sliderObject.transform as RectTransform;
            if (sliderRect != null)
            {
                sliderRect.anchorMin = new Vector2(0f, 0.5f);
                sliderRect.anchorMax = new Vector2(1f, 0.5f);
                sliderRect.pivot = new Vector2(0.5f, 0.5f);
                sliderRect.sizeDelta = new Vector2(0f, Mathf.Max(18f, hitAreaHeight));
            }

            var solidSprite = GetSolidSprite();

            // THE SLIDER'S OWN IMAGE IS ITS HIT SURFACE, NOT A TRACK BACKING. It arrives from the prefab filled with a
            // near-black, which draws a full-height bar across the whole row and reads as banding rather than as a
            // control - and against the framed plate behind it, as a brown smear. The visible track is the Fill child
            // and the grab area is the HitArea child, so this only has to catch pointer events: alpha does not affect
            // raycasting, which is why clearing the colour costs nothing.
            var body = sliderObject.GetComponent<Image>();
            if (body != null)
            {
                body.sprite = null;
                body.color = new Color(0f, 0f, 0f, 0f);
            }

            // Kept for a slider built with a Background child - the prefab's own has none, so this is a no-op there.
            var background = sliderObject.transform.Find("Background")?.GetComponent<Image>();
            if (background != null)
            {
                background.sprite = solidSprite;
                background.type = Image.Type.Sliced;
                background.color = new Color(0f, 0f, 0f, 0f);
            }

            var fill = sliderObject.transform.Find("Fill Area/Fill")?.GetComponent<Image>();
            if (fill != null)
            {
                fill.sprite = solidSprite;
                fill.type = Image.Type.Sliced;
                fill.color = new Color(0.83f, 0.36f, 0.19f, 0.95f);
            }

            var handle = sliderObject.transform.Find("Handle Slide Area/Handle")?.GetComponent<Image>();
            if (handle != null)
            {
                handle.sprite = solidSprite;
                handle.type = Image.Type.Sliced;
                handle.color = new Color(0.96f, 0.82f, 0.67f, 1f);
            }

            ConfigureSliderInteractionPresentation(slider, hitAreaHeight, trackHeight, handleSize);

            return slider;
        }

        public static void ConfigureSliderInteractionPresentation(Slider slider, float hitAreaHeight, float trackHeight, float handleSize)
        {
            if (slider == null) return;

            // HERE RATHER THAN ONLY IN CreateSlider, BECAUSE SLIDERS ARE REUSED. The rows look their slider up by name
            // and keep it across rebuilds, so a colour written at creation time is written once and then never again -
            // which is why clearing it in CreateSlider changed nothing on screen. This runs for both paths.
            var body = slider.GetComponent<Image>();
            if (body != null && body.color.a > 0f)
            {
                body.sprite = null;
                body.color = new Color(0f, 0f, 0f, 0f);
            }

            var sliderRect = slider.transform as RectTransform;
            if (sliderRect == null) return;

            var hitHeight = Mathf.Max(18f, hitAreaHeight);
            var actualTrackHeight = Mathf.Clamp(trackHeight, 2f, hitHeight);
            var actualHandleSize = Mathf.Clamp(handleSize, 6f, hitHeight);
            var halfTrack = actualTrackHeight * 0.5f;

            var hitAreaImage = FindChildComponent<Image>(slider.transform, "HitArea");
            if (hitAreaImage == null)
            {
                var hitAreaRect = CreateRectTransform("HitArea", slider.transform);
                hitAreaRect.SetAsFirstSibling();
                hitAreaImage = hitAreaRect.gameObject.AddComponent<Image>();
            }

            var hitRect = hitAreaImage.rectTransform;
            hitRect.anchorMin = Vector2.zero;
            hitRect.anchorMax = Vector2.one;
            hitRect.offsetMin = Vector2.zero;
            hitRect.offsetMax = Vector2.zero;

            hitAreaImage.sprite = GetSolidSprite();
            hitAreaImage.type = Image.Type.Sliced;
            hitAreaImage.color = new Color(1f, 1f, 1f, 0f);
            hitAreaImage.raycastTarget = true;

            // A TRACK HAS TO BE BUILT, because DefaultControls.CreateSlider only makes a 'Background' child when it is
            // handed a background sprite resource - and it is handed an empty one - so the branch below has always
            // been dead and the slider has never had anything to draw its groove into. This is the child the art's
            // groove goes on. Created first so it renders behind the fill and the knob.
            var trackImage = FindChildComponent<Image>(slider.transform, "Track");
            if (trackImage == null)
            {
                var trackRect = CreateRectTransform("Track", slider.transform);
                trackRect.SetAsFirstSibling();
                trackImage = trackRect.gameObject.AddComponent<Image>();
                trackImage.raycastTarget = false;
            }

            var artwork = ApplySliderArt(slider, trackImage);

            // THE ART'S CAPS ARE ITS OWN EDGES, so the flat layout's inset has to go when art is bound - otherwise the
            // rounded end is pushed in by ten units and the groove reads as a bar floating inside the row rather than
            // as a channel through it.
            var inset = artwork ? 0f : 10f;

            var trackRectTransform = trackImage.rectTransform;
            trackRectTransform.anchorMin = new Vector2(0f, 0.5f);
            trackRectTransform.anchorMax = new Vector2(1f, 0.5f);
            trackRectTransform.pivot = new Vector2(0.5f, 0.5f);
            trackRectTransform.offsetMin = new Vector2(inset, -halfTrack);
            trackRectTransform.offsetMax = new Vector2(-inset, halfTrack);

            var backgroundRect = slider.transform.Find("Background") as RectTransform;
            if (backgroundRect != null)
            {
                backgroundRect.anchorMin = new Vector2(0f, 0.5f);
                backgroundRect.anchorMax = new Vector2(1f, 0.5f);
                backgroundRect.offsetMin = new Vector2(inset, -halfTrack);
                backgroundRect.offsetMax = new Vector2(-inset, halfTrack);
            }

            var fillAreaRect = slider.transform.Find("Fill Area") as RectTransform;
            if (fillAreaRect != null)
            {
                fillAreaRect.anchorMin = new Vector2(0f, 0.5f);
                fillAreaRect.anchorMax = new Vector2(1f, 0.5f);
                fillAreaRect.offsetMin = new Vector2(inset, -halfTrack);
                fillAreaRect.offsetMax = new Vector2(-inset, halfTrack);
            }

            var handleSlideAreaRect = slider.transform.Find("Handle Slide Area") as RectTransform;
            if (handleSlideAreaRect != null)
            {
                handleSlideAreaRect.anchorMin = Vector2.zero;
                handleSlideAreaRect.anchorMax = Vector2.one;
                handleSlideAreaRect.offsetMin = new Vector2(inset, 0f);
                handleSlideAreaRect.offsetMax = new Vector2(-inset, 0f);
            }

            var handleRect = slider.handleRect;
            if (handleRect != null)
            {
                // THE WIDTH ONLY, AND THE ANCHORS DELIBERATELY LEFT ALONE. Slider.UpdateVisuals drives the handle's
                // anchors - it writes y 0..1 and registers them with a DrivenRectTransformTracker - so writing them
                // here is at best ignored and at worst makes the handle look fixed while it still draws stretched.
                // The height is squared up in CharacterCreatorBodyTabHelper.SquareHandle, which is the first place the
                // slide area's real height is known.
                handleRect.sizeDelta = new Vector2(actualHandleSize, handleRect.sizeDelta.y);
            }

            slider.interactable = true;
            slider.enabled = true;
        }

        /// <summary>
        ///     The three pieces of the slider art, pushed in by the controller before it builds any slider.
        /// </summary>
        /// <remarks>
        ///     STATIC BECAUSE THE SLIDER BUILDERS ARE. <c>CreateSlider</c> and
        ///     <c>ConfigureSliderInteractionPresentation</c> are static and are called from five places across the
        ///     controller and the tab helpers, so threading three sprites through every signature would touch all five
        ///     for a value that never varies within a build. Unset - in a build with no art bound - every slider falls
        ///     back to the flat fills it was drawn from.
        /// </remarks>
        public static Sprite SliderTrackArt { get; private set; }

        public static Sprite SliderFillArt { get; private set; }

        public static Sprite SliderHandleArt { get; private set; }

        public static void SetSliderArt(Sprite track, Sprite fill, Sprite handle)
        {
            SliderTrackArt = track;
            SliderFillArt = fill;
            SliderHandleArt = handle;
        }

        /// <summary>
        ///     Binds the groove, the fill and the knob to a slider, and reports whether it had any art to bind.
        /// </summary>
        /// <remarks>
        ///     THE THREE PIECES COME FROM ONE TILE that was cut apart by the extractor, because the art draws a slider
        ///     at one value - groove, gradient and knob, flat. Binding them here is what turns that picture back into a
        ///     control: the groove is the track, the gradient is the fill uGUI sizes, and the knob is the handle it
        ///     moves.
        ///     <para>
        ///         Sliced for the groove and the fill, Simple for the knob. The first two are stretched across a row
        ///         many times their own width and their borders are what keep the rounded caps round; the knob is drawn
        ///         at its own size and must not be stretched at all.
        ///     </para>
        /// </remarks>
        /// <summary>
        ///     Re-applies the slider art to a slider that already exists.
        /// </summary>
        /// <remarks>
        ///     FOR SLIDERS THE BUILD DID NOT CONFIGURE. The art is normally put on by
        ///     <c>ConfigureSliderInteractionPresentation</c>, which runs when a slider is created or reused - but the
        ///     row sliders are long-lived objects that survive across rebuilds, and they were coming back with the
        ///     TRACK's art (baked into the prefab) and a bare fill and handle carrying the flat fallback tints instead.
        ///     Measured after a full pipeline run: Track = Slider_Groove, Fill = NONE, Handle = NONE, while the
        ///     controller held all three sprites. Calling this from the deferred row pass, which already walks every
        ///     row, makes it independent of which build path a given slider came through.
        /// </remarks>
        public static bool ApplySliderArt(Slider slider)
        {
            if (slider == null) return false;

            return ApplySliderArt(slider, FindChildComponent<Image>(slider.transform, "Track"));
        }

        private static bool ApplySliderArt(Slider slider, Image track)
        {
            var bound = false;

            if (track != null && SliderTrackArt != null)
            {
                track.sprite = SliderTrackArt;
                track.type = Image.Type.Sliced;
                track.color = Color.white;
                bound = true;
            }

            var fill = FindChildComponent<Image>(slider.transform, "Fill");
            if (fill != null && SliderFillArt != null)
            {
                fill.sprite = SliderFillArt;
                fill.type = Image.Type.Sliced;
                fill.color = Color.white;
                bound = true;
            }

            var handle = slider.handleRect != null ? slider.handleRect.GetComponent<Image>() : null;
            if (handle != null && SliderHandleArt != null)
            {
                handle.sprite = SliderHandleArt;
                handle.type = Image.Type.Simple;
                handle.color = Color.white;
                bound = true;
            }

            return bound;
        }

        public static Button CreateActionButton(Transform parent, string objectName, string label, Action callback, Color normalTint, Action sfxCallback)
        {
            var buttonObject = DefaultControls.CreateButton(new DefaultControls.Resources());
            buttonObject.name = objectName;
            buttonObject.transform.SetParent(parent, false);

            var button = buttonObject.GetComponent<Button>();
            var image = buttonObject.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = GetSolidSprite();
                image.type = Image.Type.Sliced;
                image.color = normalTint;
            }

            var legacyText = buttonObject.GetComponentInChildren<Text>(true);
            if (legacyText != null)
            {
                legacyText.raycastTarget = false;
                legacyText.text = label;
                legacyText.fontStyle = FontStyle.Bold;
                legacyText.color = new Color(0.96f, 0.91f, 0.80f, 1f);
                legacyText.resizeTextForBestFit = false;
            }

            var tmpLabel = buttonObject.GetComponentInChildren<TMP_Text>(true);
            if (tmpLabel != null) tmpLabel.raycastTarget = false;

            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() =>
            {
                sfxCallback?.Invoke();
                callback?.Invoke();
            });
            return button;
        }

        public static Button CreateTabButton(Transform parent, string objectName, string label, Action callback, Color normalTint, Action sfxCallback)
        {
            var button = CreateActionButton(parent, objectName, label, callback, normalTint, sfxCallback);
            var layout = button.gameObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = 1f;
            layout.preferredHeight = 30f;
            return button;
        }

        public static Button CreateCycleButton(Transform parent, string objectName, string label, Action callback, Color normalTint, Action sfxCallback)
        {
            var button = CreateActionButton(parent, objectName, label, callback, normalTint, sfxCallback);
            var layout = button.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = 30f;
            layout.minWidth = 30f;
            layout.preferredHeight = 30f;
            return button;
        }
    }
}
