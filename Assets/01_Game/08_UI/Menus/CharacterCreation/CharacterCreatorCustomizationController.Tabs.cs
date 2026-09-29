using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.Menus.CharacterCreation
{
    public sealed partial class CharacterCreatorCustomizationController
    {
        /// <summary>The category names, in the order the rail draws them.</summary>
        private static readonly string[] CategoryNames = { "Body", "Hair", "Skin", "Presets" };

        /// <summary>
        ///     How far an unselected category card is dropped back.
        /// </summary>
        /// <remarks>
        ///     DARKENED, NOT FADED. Dropping the alpha lets the scene behind the panel show through the card's own
        ///     black plate, so an unselected card stops reading as a card at all - it looks like the art failed to
        ///     load. Multiplying the colour keeps the plate opaque and just takes the light out of it.
        /// </remarks>
        private static readonly Color InactiveCardTint = new(0.55f, 0.55f, 0.58f, 1f);

        private readonly List<string> _categoryCardNames = new List<string>();

        private readonly List<Image> _categoryCardArt = new List<Image>();

        /// <summary>
        ///     Makes the four category cards select their tab, and shows which one is current.
        /// </summary>
        /// <remarks>
        ///     THE CARDS REPLACED THE TAB STRIP. That strip is hidden - a second row of the same four controls was
        ///     redundant once the cards could do the job - so without this the category could not be changed at all.
        ///     <para>
        ///         THE CARDS CARRY NO BUTTON OF THEIR OWN. They are built by the editor's layout pass as decoration,
        ///         and that pass deliberately leaves them unwired because nothing in the runtime used to look for them.
        ///         One is added here and reused across rebuilds rather than stacked: this runs on every enable.
        ///     </para>
        ///     <para>
        ///         BOUND LAZILY, ON FIRST USE. <c>SetActiveTab</c> runs during initialisation, before any build is
        ///         guaranteed to have happened, so binding from the state change rather than from a build method makes
        ///         the order irrelevant.
        ///     </para>
        /// </remarks>
        private void BindCategoryCards()
        {
            var rail = transform.Find("CategoryRail");
            if (rail == null) return;

            _categoryCardNames.Clear();
            _categoryCardArt.Clear();

            foreach (var category in CategoryNames)
            {
                var card = rail.Find("Card_" + category);
                if (card == null) continue;

                var button = card.GetComponent<Button>();
                if (button == null) button = card.gameObject.AddComponent<Button>();

                var image = card.GetComponent<Image>();
                button.targetGraphic = image;

                // Cleared first: each listener captures its own category, and a rebuild that re-added without
                // clearing would leave the previous build's closure on the same event.
                button.onClick.RemoveAllListeners();
                var selected = category;
                button.onClick.AddListener(() => SetActiveTab(selected));

                _categoryCardNames.Add(category);
                _categoryCardArt.Add(image);
            }
        }

        /// <summary>
        ///     Marks the current category's card, and drops the others back.
        /// </summary>
        /// <remarks>
        ///     THE ART CARRIES BOTH STATES. Every category is drawn twice on the second sheet - dark for unselected,
        ///     gold for selected - so the card is SWAPPED rather than dimmed, and the gold tile is what says which
        ///     category is current. Dimming is kept as the fallback for a project with no card tiles bound.
        /// </remarks>
        private void RefreshCategoryCards(string active)
        {
            if (_categoryCardArt.Count == 0) BindCategoryCards();

            for (var i = 0; i < _categoryCardArt.Count; i++)
            {
                var image = _categoryCardArt[i];
                if (image == null) continue;

                var isActive = _categoryCardNames[i] == active;
                var tile = CardTileFor(_categoryCardNames[i], isActive);

                if (tile != null)
                {
                    image.sprite = tile;
                    image.color = Color.white;
                    continue;
                }

                image.color = isActive ? Color.white : InactiveCardTint;
            }
        }

        /// <summary>The card tile for a category in the state it is being drawn in, or null when none is bound.</summary>
        private Sprite CardTileFor(string category, bool isActive)
        {
            if (cardIcons == null || string.IsNullOrEmpty(category)) return null;

            foreach (var binding in cardIcons)
                if (binding.tabName == category)
                    return isActive ? binding.selected : binding.idle;

            return null;
        }

        private void EnsureBodyTabUi()
        {
            CharacterCreatorBodyTabHelper.EnsureBodyTabUi(
                _bodyTabRoot,
                optionCatalog,
                _bodyControlSliders,
                _bodyControlValueLabels,
                SliderHitAreaHeight,
                SliderTrackVisualHeight,
                SliderHandleVisualSize,
                RowSpacing,
                rowIcons,
                scrollbarTrack,
                scrollbarHandle,
                RefreshAllBodyControlUi,
                RebindBodySliderEvents);
        }

        private void RemoveDeprecatedBodySelectorControls()
        {
            CharacterCreatorBodyTabHelper.RemoveDeprecatedBodySelectorControls(_bodyTabRoot);
        }

        private RectTransform EnsureBodySliderScrollContent()
        {
            return CharacterCreatorBodyTabHelper.EnsureBodySliderScrollContent(
                _bodyTabRoot,
                RowSpacing,
                SliderHitAreaHeight,
                SliderTrackVisualHeight,
                SliderHandleVisualSize);
        }

        private void RemoveLegacyBodyRowsOutsideScrollContent(RectTransform bodySliderContent)
        {
            CharacterCreatorBodyTabHelper.RemoveLegacyBodyRowsOutsideScrollContent(_bodyTabRoot, bodySliderContent, optionCatalog);
        }

        private void EnsureHairTabUi()
        {
            if (_hairTabRoot == null) return;

            var hairRow = FindChildRectTransform(_hairTabRoot, "HairRow");
            if (hairRow == null)
            {
                hairRow = CreateRow(_hairTabRoot, "HairRow", 34f);
                CreateLabel(hairRow, "HairLabel", "Hair", 16f, FontStyles.Bold, 76f);
                _hairPrevButton = CreateCycleButton(hairRow, "HairPrevButton", "<", () => CycleHair(-1));
                _hairValueLabel = CreateLabel(hairRow, "HairValue", "None", 15f, FontStyles.Bold);
                _hairNextButton = CreateCycleButton(hairRow, "HairNextButton", ">", () => CycleHair(1));
            }
            else
            {
                _hairPrevButton = FindChildComponent<Button>(hairRow, "HairPrevButton");
                _hairValueLabel = FindChildComponent<TMP_Text>(hairRow, "HairValue");
                _hairNextButton = FindChildComponent<Button>(hairRow, "HairNextButton");
            }

            var beardRow = FindChildRectTransform(_hairTabRoot, "BeardRow");
            if (beardRow == null)
            {
                beardRow = CreateRow(_hairTabRoot, "BeardRow", 34f);
                CreateLabel(beardRow, "BeardLabel", "Beard", 16f, FontStyles.Bold, 76f);
                _beardPrevButton = CreateCycleButton(beardRow, "BeardPrevButton", "<", () => CycleBeard(-1));
                _beardValueLabel = CreateLabel(beardRow, "BeardValue", "None", 15f, FontStyles.Bold);
                _beardNextButton = CreateCycleButton(beardRow, "BeardNextButton", ">", () => CycleBeard(1));
            }
            else
            {
                _beardPrevButton = FindChildComponent<Button>(beardRow, "BeardPrevButton");
                _beardValueLabel = FindChildComponent<TMP_Text>(beardRow, "BeardValue");
                _beardNextButton = FindChildComponent<Button>(beardRow, "BeardNextButton");
            }

            var helpText = FindChildComponent<TMP_Text>(_hairTabRoot, "HairHelp");
            if (helpText == null)
            {
                helpText = CreateLabel(
                    _hairTabRoot,
                    "HairHelp",
                    "Hair and beard options are filtered by the selected gender.",
                    12f,
                    FontStyles.Italic);
                helpText.color = new Color(0.90f, 0.86f, 0.78f, 0.86f);
                helpText.textWrappingMode = TextWrappingModes.Normal;
                var layout = helpText.gameObject.AddComponent<LayoutElement>();
                layout.preferredHeight = 40f;
            }

            // LAST, SO IT SITS UNDER THE ROWS THE TAB ALREADY HAS rather than being pushed around by them.
            EnsureHairOptionGrid();
        }

        private void EnsureSkinTabUi()
        {
            if (_skinTabRoot == null) return;

            CreateToneRow(
                _skinTabRoot,
                "SkinToneRow",
                "Skin Tone",
                skinToneIcon,
                out _skinToneSlider,
                out _skinToneValueLabel,
                HandleSkinToneChanged);

            CreateToneRow(
                _skinTabRoot,
                "HairToneRow",
                "Hair Tone",
                hairToneIcon,
                out _hairToneSlider,
                out _hairToneValueLabel,
                HandleHairToneChanged);

            // NO GLYPH, SO THE WORDS STAY. The sheet's third tile in this band is the beard, which belongs to the Hair
            // tab's own control rather than to Eye Tone - and reusing it here would label the row wrongly to save a
            // binding.
            CreateToneRow(
                _skinTabRoot,
                "EyeToneRow",
                "Eye Tone",
                null,
                out _eyeToneSlider,
                out _eyeToneValueLabel,
                HandleEyeToneChanged);

            // THE ROWS ARE BUILT AND STYLED IN ONE PASS, SO THEIR COLUMNS CANNOT BE PLACED IN THAT PASS. A row has a
            // width only after a layout, and until then every column fraction has nothing to be a fraction OF - which
            // left this tab's sliders zero-width with a caption squeezed to a single letter. The pass re-runs the
            // placement as soon as the tab can be measured.
            //
            // COLUMNS ONLY: the body tab's pitch divides a scrolling viewport into five rows and would stretch these
            // three to a fifth of the tab each, which is a body-list rule rather than a row rule.
            CharacterCreatorBodyRowLayoutPass.Schedule(
                _skinTabRoot,
                SliderHitAreaHeight,
                SliderTrackVisualHeight,
                SliderHandleVisualSize,
                false);
        }

        private void EnsurePresetsTabUi()
        {
            if (_presetsTabRoot == null) return;

            // THE RANDOMIZE BUTTON IS GONE FROM THIS TAB, including one an older build left behind. Randomising lives in
            // the top bar, where it acts on the character as a whole; a preset is something the player saved, and this
            // tab is now only about keeping and loading those.
            var legacyRandomize = FindChildComponent<Button>(_presetsTabRoot, "RandomAppearanceButton");
            if (legacyRandomize != null) DestroyObject(legacyRandomize.gameObject);

            _resetAppearanceButton = FindChildComponent<Button>(_presetsTabRoot, "ResetAppearanceButton");
            if (_resetAppearanceButton == null)
            {
                _resetAppearanceButton =
                    CreateActionButton(_presetsTabRoot, "ResetAppearanceButton", "RESET", ResetAppearance);
                _resetAppearanceButton.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
            }

            _statusLabel = FindChildComponent<TMP_Text>(_presetsTabRoot, "StatusLabel");
            if (_statusLabel == null)
            {
                _statusLabel = CreateLabel(
                    _presetsTabRoot,
                    "StatusLabel",
                    "Save the character here, or load one you saved earlier.",
                    12f,
                    FontStyles.Italic);
                _statusLabel.textWrappingMode = TextWrappingModes.Normal;
                _statusLabel.color = new Color(0.91f, 0.87f, 0.79f, 0.88f);

                const float statusLabelPreferredHeight = 60f;
                var layout = _statusLabel.gameObject.AddComponent<LayoutElement>();
                layout.preferredHeight = statusLabelPreferredHeight;
            }

            EnsurePresetProfileUi();
        }

        private static void CreateToneRow(
            RectTransform parent,
            string rowName,
            string displayName,
            Sprite icon,
            out Slider slider,
            out TMP_Text valueLabel,
            Action<float> callback)
        {
            CharacterCreatorBodyTabHelper.CreateToneRow(
                parent,
                rowName,
                displayName,
                icon,
                SliderHitAreaHeight,
                SliderTrackVisualHeight,
                SliderHandleVisualSize,
                RowSpacing,
                out slider,
                out valueLabel,
                callback);
        }

        private static void EnsureTwoLineSliderControl(
            RectTransform parent,
            string controlRootName,
            string displayName,
            float preferredHeight,
            out Slider slider,
            out TMP_Text valueLabel)
        {
            slider = null;
            valueLabel = null;

            if (parent == null) return;

            var controlRoot = FindChildRectTransform(parent, controlRootName) ??
                               CreateRectTransform(controlRootName, parent);
            PrepareTwoLineSliderControlContainer(controlRoot, preferredHeight);
            var labelName = controlRootName + "Label";
            var sliderName = controlRootName + "Slider";
            var valueName = controlRootName + "Value";

            var headerRow = FindChildRectTransform(controlRoot, "HeaderRow");
            if (headerRow == null)
            {
                ClearChildren(controlRoot);
                headerRow = CreateRow(controlRoot, "HeaderRow", 22f);
            }

            var headerRowLayout = headerRow.GetComponent<HorizontalLayoutGroup>();
            if (headerRowLayout != null)
            {
                headerRowLayout.spacing = Mathf.Max(4f, RowSpacing * 0.5f);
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

            var headerLabel = FindChildComponent<TMP_Text>(headerRow, labelName) ??
                               CreateLabel(headerRow, labelName, displayName, 14f, FontStyles.Normal);
            headerLabel.text = displayName;

            valueLabel = FindChildComponent<TMP_Text>(headerRow, valueName) ??
                         CreateLabel(headerRow, valueName, "0.50", 13f, FontStyles.Bold, 44f);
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

            slider = FindChildComponent<Slider>(controlRoot, sliderName) ?? CreateSlider(controlRoot, sliderName);
            ConfigureSliderInteractionPresentation(slider);

            var sliderLayout = slider.gameObject.GetComponent<LayoutElement>() ??
                                slider.gameObject.AddComponent<LayoutElement>();
            sliderLayout.flexibleWidth = 1f;
            sliderLayout.minWidth = 0f;
            sliderLayout.preferredWidth = 0f;
            var hitHeight = Mathf.Max(18f, SliderHitAreaHeight);
            sliderLayout.minHeight = hitHeight;
            sliderLayout.preferredHeight = hitHeight;

            var controlLayout = controlRoot.GetComponent<LayoutElement>();
            if (controlLayout != null)
            {
                // Keep the row tall enough for header + spacing + expanded slider hit area.
                var requiredHeight = 22f + 2f + hitHeight;
                controlLayout.minHeight = Mathf.Max(controlLayout.minHeight, requiredHeight);
                controlLayout.preferredHeight = Mathf.Max(controlLayout.preferredHeight, requiredHeight);
            }
        }

        private static void PrepareTwoLineSliderControlContainer(RectTransform controlRoot, float preferredHeight)
        {
            if (controlRoot == null) return;

            var horizontalLayout = controlRoot.GetComponent<HorizontalLayoutGroup>();
            if (horizontalLayout != null) DestroyComponent(horizontalLayout);

            var verticalLayout = controlRoot.GetComponent<VerticalLayoutGroup>() ??
                                 controlRoot.gameObject.AddComponent<VerticalLayoutGroup>();
            verticalLayout.padding = new RectOffset(0, 0, 0, 0);
            verticalLayout.spacing = 2f;
            verticalLayout.childAlignment = TextAnchor.UpperCenter;
            verticalLayout.childControlWidth = true;
            verticalLayout.childControlHeight = true;
            verticalLayout.childForceExpandWidth = true;
            verticalLayout.childForceExpandHeight = false;

            var layoutElement = controlRoot.GetComponent<LayoutElement>() ??
                                controlRoot.gameObject.AddComponent<LayoutElement>();
            layoutElement.minHeight = preferredHeight;
            layoutElement.preferredHeight = preferredHeight;
            layoutElement.minWidth = 0f;
            layoutElement.preferredWidth = 0f;
            layoutElement.flexibleWidth = 1f;
        }

        private static void ClearChildren(Transform parent)
        {
            if (parent == null) return;

            for (var index = parent.childCount - 1; index >= 0; index--)
            {
                var child = parent.GetChild(index);
                if (child == null) continue;

                if (Application.isPlaying)
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
                else
                {
                    DestroyImmediate(child.gameObject);
                }
            }
        }

        private static void DestroyComponent(Component component)
        {
            if (component == null) return;

            if (Application.isPlaying)
                Destroy(component);
            else
                DestroyImmediate(component);
        }

        private static void DestroyUnityObject(UnityEngine.Object target)
        {
            if (target == null) return;

            if (Application.isPlaying)
                Destroy(target);
            else
                DestroyImmediate(target);
        }
    }
}
