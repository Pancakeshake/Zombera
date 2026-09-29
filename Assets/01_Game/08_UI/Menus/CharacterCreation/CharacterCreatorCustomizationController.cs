#region

using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UMA;
using UMA.CharacterSystem;
using Zombera.Core;
using Object = UnityEngine.Object;

#endregion

// ReSharper disable ConvertIfStatementToConditionalTernaryExpression
// ReSharper disable ConvertIfStatementToReturnStatement
// ReSharper disable InvertIf
// ReSharper disable ForCanBeConvertedToForeach
// ReSharper disable UseDeconstruction
// ReSharper disable ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
// ReSharper disable ConvertToConstant

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Runtime customization UI for Phase 3 controls (body, hair/beard, skin, presets).
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed partial class CharacterCreatorCustomizationController : MonoBehaviour
    {
        private const string HeightDnaName = "height";

        // Tone gradient endpoints are sourced from CharacterCreatorStyle — no duplicate definitions here.

        private const string MaleSymbol = "\u2642";
        private const string FemaleSymbol = "\u2640";

        [Header("Catalog")] [SerializeField] private CharacterAppearanceCatalog optionCatalog;

        /// <summary>
        ///     Per-row glyphs, each bound to the control it belongs to.
        /// </summary>
        /// <remarks>
        ///     A SERIALIZED REFERENCE, FOR THE SAME REASON <c>optionCatalog</c> IS ONE. The art lives under
        ///     <c>Assets/02_Shared/Art/</c>, which is not a <c>Resources</c> folder, so there is no path the runtime can
        ///     use to reach it. It is assigned by the layout builder, and its absence is survivable: the rows simply
        ///     render as text alone.
        /// </remarks>
        [SerializeField] private CharacterCreatorRowIcon[] rowIcons;

        /// <summary>
        ///     The Skin tab's tone-row glyphs, bound by the layout builder for the same reason as the rest.
        /// </summary>
        /// <remarks>
        ///     ONE PER ROW THAT HAS ONE, AND DELIBERATELY NOT THREE. The sheet draws a skin swatch, a hair silhouette
        ///     and a beard glyph in that band; the beard belongs to the Hair tab's own control rather than to the Eye
        ///     Tone row, so the third row keeps its words. That is the same path a missing binding takes - a row with
        ///     no glyph draws its caption - which is what makes "not yet cut" and "not wanted" one case to handle.
        /// </remarks>
        [SerializeField] private Sprite skinToneIcon;

        [SerializeField] private Sprite hairToneIcon;

        /// <summary>
        ///     The portraits the Hair tab's style picker wears, in the order the extractor cut them.
        /// </summary>
        /// <remarks>
        ///     A SERIALIZED LIST FOR THE USUAL REASON - the art is outside any <c>Resources</c> folder, so a running game
        ///     cannot reach it by path. The names say where each tile came from (<c>OptionIcon_03</c>) rather than what
        ///     it depicts, because which portrait suits which hairstyle is a judgement about the art; the styles are
        ///     fewer than the portraits in some races and more in others, so the picker pairs them by position and wraps.
        ///     <para>
        ///         EMPTY MEANS NO PICKER. Without this list the Hair tab keeps its arrows and nothing else, which is what
        ///         a project that has not cut the second sheet should look like.
        ///     </para>
        /// </remarks>
        [SerializeField] private Sprite[] hairOptionIcons;

        /// <summary>
        ///     The gender toggle's four tiles, referenced for the same reason <see cref="rowIcons" /> is.
        /// </summary>
        /// <remarks>
        ///     THE ART ALREADY ENCODES WHICH SIDE IS CHOSEN, so the button swaps between the idle and selected tiles
        ///     instead of tinting one. It used to be painted a flat colour - blue for the male side, pink for the
        ///     female - over a solid fill, because the tiles could not be reached at runtime; that read as two loose
        ///     coloured rectangles rather than as the toggle the art draws.
        /// </remarks>
        [SerializeField] private Sprite genderMaleIdle;

        [SerializeField] private Sprite genderMaleSelected;

        [SerializeField] private Sprite genderFemaleIdle;

        [SerializeField] private Sprite genderFemaleSelected;

        /// <summary>
        ///     Each tab's idle and selected tiles, bound by the layout builder.
        /// </summary>
        /// <remarks>
        ///     The atlas draws a selected tab and an idle tab, so the runtime swaps between them instead of tinting -
        ///     see <see cref="CharacterCreatorTabIcon" />. Unbound, the tabs fall back to the flat tints.
        /// </remarks>
        [SerializeField] private CharacterCreatorTabIcon[] tabIcons;

        /// <summary>
        ///     Each rail card's two tiles - unselected and gold - bound by the layout builder.
        /// </summary>
        /// <remarks>
        ///     The same shape as <see cref="tabIcons" />, because a card is a category selector just as a tab is.
        ///     Unbound, the active card is shown by dimming the others instead of swapping art.
        /// </remarks>
        [SerializeField] private CharacterCreatorTabIcon[] cardIcons;

        /// <summary>
        ///     The scrollbar's two pieces, bound by the layout builder.
        /// </summary>
        /// <remarks>
        ///     THE ART DRAWS THE WHOLE CONTROL IN ONE TILE - track, chevrons and handle - so the extractor splits it:
        ///     a Scrollbar supplies its own handle and moves it, and the tile's handle would otherwise sit behind the
        ///     moving one, stationary. Unbound, the bar falls back to the flat fills it was built from.
        /// </remarks>
        [SerializeField] private Sprite scrollbarTrack;

        [SerializeField] private Sprite scrollbarHandle;

        /// <summary>
        ///     The slider's three pieces, bound by the layout builder.
        /// </summary>
        /// <remarks>
        ///     ONE TILE, CUT THREE WAYS. The atlas draws a whole slider - groove, gradient fill and knob - as a single
        ///     392x36 picture with the knob at a fixed position, so the extractor splits it into these. Bound here and
        ///     pushed into the factory before a slider is built; unbound, the rows fall back to flat fills.
        /// </remarks>
        [SerializeField] private Sprite sliderTrack;

        [SerializeField] private Sprite sliderFill;

        [SerializeField] private Sprite sliderHandle;

        // The flat fill used to be cached here as well as in the factory. Two instances made every "does this already
        // have art?" test unreliable, so it now lives in one place - see CharacterCreatorSurface.
        [SerializeField] private RectTransform customizationPanelRoot;

        [Header("Colors")] [SerializeField] private Color panelTint = CharacterCreatorStyle.CustomizationPanelTint;

        [SerializeField] private Color tabNormalTint = CharacterCreatorStyle.TabNormalTint;
        [SerializeField] private Color tabActiveTint = CharacterCreatorStyle.TabActiveTint;
        [SerializeField] private Color panelBackgroundTint = new(1f, 1f, 1f, 1f);

        [Header("Layout")] [SerializeField] private Vector2 panelAnchorMin = new(0.62f, 0.12f);

        [SerializeField] private Vector2 panelAnchorMax = new(0.98f, 0.90f);

        /// <summary>
        ///     Inset of the tab content area inside the panel, in design units: left, bottom, right, top.
        /// </summary>
        /// <remarks>
        ///     SERIALIZED SO THE LAYOUT TOOL CAN DRIVE IT, and zero by default so a panel that nobody has laid out
        ///     behaves exactly as it always did.
        ///     <para>
        ///         The content area has to start BELOW the tab strip. It did not: the strip occupied panel-space y
        ///         257..325 and the first row's header y 317..339, so the BODY button and the first label were drawn
        ///         through each other. The obvious place to fix that is the layout builder, and that does not work -
        ///         the tab roots are reset to a full-bleed stretch on every build, which throws away any rectangle the
        ///         builder writes on them. Putting the figure here, where the runtime already owns the stretch, is what
        ///         makes it survive.
        ///     </para>
        /// </remarks>
        [SerializeField] private Vector4 tabContentPadding = Vector4.zero;

        [Tooltip(
            "Clamp manual slider output to a safe DNA range to avoid extreme body morphs. Applies to all non-height controls.")]
        [SerializeField]
        private Vector2 bodyDnaOutputRange = new(0.40f, 0.60f);

        [Tooltip("Even tighter clamp for proportion controls that can look uncanny quickly (head/limb/feet).")]
        [SerializeField]
        private Vector2 lockedBodyDnaOutputRange = new(0.45f, 0.55f);

        [Tooltip(
            "Height DNA is scaled by Body Slider Output Max. This range is expressed in normalized [0..1] of that max.")]
        [SerializeField]
        private Vector2 heightDnaOutputRangeNormalized = new(0.46f, 0.54f);

        [Header("Randomization")]
        //
        // THESE THREE ARE DELIBERATELY NOT SERIALIZED, AND THAT IS THE FIX RATHER THAN AN OVERSIGHT.
        //
        // They used to be [SerializeField], and the scene held 0.48-0.52 for the body sliders, 0.49-0.51 for height and
        // 0.50-0.51 for the locked ones - spans of two to four per cent of the slider's travel. That is why RANDOM
        // appeared to do nothing: it was rolling inside a range too narrow to produce a visible change on any field,
        // while the skin, hair and eye tones (whose ranges were sensible) visibly moved. A serialized value silently
        // wins over the initialiser, so while these were published as fields, correcting the numbers in code could not
        // take effect. As plain fields the values below are the values used.
        //
        // The locked range stays narrower than the rest on purpose: those are the controls the catalog marks as
        // proportions not to throw around, and they should still vary, just less.
        private Vector2 randomBodySliderRange = new(0.05f, 0.95f);
        private Vector2 randomHeightSliderRange = new(0.05f, 0.95f);
        private Vector2 randomLockedProportionSliderRange = new(0.25f, 0.75f);

        [SerializeField] private Vector2 randomSkinToneRange = new(0.40f, 0.65f);
        [SerializeField] private Vector2 randomHairToneRange = new(0.25f, 0.75f);
        [SerializeField] private Vector2 randomEyeToneRange = new(0.35f, 0.75f);

        [Header("Preview Camera")] [SerializeField]
        private Camera previewCamera;

        private readonly List<string> _beardOptions = new();
        private readonly Dictionary<string, Slider> _bodyControlSliders = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TMP_Text> _bodyControlValueLabels = new(StringComparer.OrdinalIgnoreCase);

        [Header("Body Controls")] [Range(0.1f, 1f)]
        private const float BodySliderOutputMax = 0.7f;

        [Header("Phase 3")] private const bool EnableRuntimeCustomizationUi = true;
        private readonly List<string> _hairOptions = new();

        [Min(0.1f)] private const float MaxPreviewDistance = 12f;
        [Min(0.1f)] private const float MinPreviewDistance = 1.6f;

        [Header("Panel Background")] private const bool PanelBackgroundPreserveAspect = false;

        [Min(0f)] private const float PanelInnerPadding = 16f;
        [Min(0f)] private const float PanelSpacing = 10f;
        [Min(1)] private const int PostApplyRefitFrames = 4;

        // Aiming the frame above the subject's centre costs footroom one-for-one, so an even margin needs a
        // zero bias. Raise it only to deliberately crop the feet in favour of headroom.
        [Range(-0.35f, 0.35f)] private const float PreviewVerticalCenterBias = 0f;

        /// <summary>
        ///     Extra vertical margin on top of the serialized top/bottom padding. Small, because the top/bottom
        ///     padding already encodes the intended margin.
        /// </summary>
        [Range(0f, 0.6f)] private const float PreviewVerticalPadding = 0.05f;

        private readonly List<string> _raceOptions = new();
        [Min(0f)] private const float RowSpacing = 8f;
        // The rows are 96 units tall and carry no caption, so the track and handle ARE the control. Sized to the art:
        // its slider tile is 36 units tall and the knob is a little taller than it is wide, so the track is drawn at
        // the tile's own height rather than scaled, and the hit area is only slightly larger than that.
        [Min(6f)] private const float SliderHandleVisualSize = 22f;
        [Min(18f)] private const float SliderHitAreaHeight = 40f;
        [Min(2f)] private const float SliderTrackVisualHeight = 36f;

        /// <summary>
        ///     Space between the two halves of the gender toggle, in design units.
        /// </summary>
        /// <remarks>
        ///     SHARED WITH THE EDITOR BUILDER, WHICH IS WHAT ACTUALLY PLACES THEM. The toggle is a
        ///     <c>HorizontalLayoutGroup</c> that the builder switches OFF and lays out by hand - two segments, each as
        ///     wide as the row is tall - so the runtime's own spacing setting never runs. Leaving the two figures
        ///     separate is how they came apart: the builder held three art pixels and the runtime held eight design
        ///     units, and only one of them was ever on screen.
        ///     <para>
        ///         At three art pixels the segments were five per cent of their own width apart and read as one
        ///         control rather than as two choices.
        ///     </para>
        /// </remarks>
        public const float GenderSegmentGap = 10f;
        private Button _beardNextButton;
        private int _beardOptionIndex;
        private Button _beardPrevButton;
        private TMP_Text _beardValueLabel;

        private Button _bodyTabButton;

        private RectTransform _bodyTabRoot;
        private CharacterAppearanceProfile _currentProfile = CharacterAppearanceProfile.CreateDefault();
        private Slider _eyeToneSlider;
        private TMP_Text _eyeToneValueLabel;
        private Button _hairNextButton;
        private int _hairOptionIndex;
        private Button _hairPrevButton;
        private Button _hairTabButton;
        private RectTransform _hairTabRoot;
        private Slider _hairToneSlider;
        private TMP_Text _hairToneValueLabel;
        private TMP_Text _hairValueLabel;

        private bool _isInitialized;
        private Button _presetsTabButton;
        private RectTransform _presetsTabRoot;

        private GameObject _previewAvatar;

        private TMP_Text _raceHeaderLabel;
        private Button _raceNextButton;

        private int _raceOptionIndex;
        private Button _racePrevButton;
        private TMP_Text _raceValueLabel;
        private int _remainingAutoFramePasses;
        private Button _resetAppearanceButton;
        private Button _skinTabButton;
        private RectTransform _skinTabRoot;

        private Slider _skinToneSlider;
        private TMP_Text _skinToneValueLabel;

        private TMP_Text _statusLabel;
        private bool _suppressCallbacks;
        private Action _uiInteractionSfxCallback;
        private Action _sliderUiInteractionSfxCallback;

        /// <summary>
        ///     Pushes the authored slider sprites into the static factory.
        /// </summary>
        /// <remarks>
        ///     MUST RUN BEFORE ANY SLIDER IS BUILT OR RESTYLED. The slider builders are static and read their art from
        ///     the factory, which falls back to flat placeholder tints when the art has not been set. A build path that
        ///     skips this therefore produces sliders that look different from the same sliders built by another path -
        ///     and which one you get depends on whether an earlier pass happened to leave the statics populated, which
        ///     is exactly the "the sliders occasionally change" behaviour. Every entry point calls this first.
        /// </remarks>
        private void EnsureSliderArtBound()
        {
            CharacterCreatorUIFactory.SetSliderArt(sliderTrack, sliderFill, sliderHandle);
        }

        /// <summary>
        ///     Re-wires sliders/buttons after the panel is shown or prefab hierarchy changes (restyle tools nest controls).
        /// </summary>
        public void EnsureCustomizationInputBindings()
        {
            if (!Application.isPlaying || !EnableRuntimeCustomizationUi) return;

            // THIS IS THE PATH PLAY MODE TAKES, AND IT USED TO SKIP THE ART. Without this the sliders are built while
            // the factory's art is still null, so they keep the flat fallback tints and only look correct by luck.
            EnsureSliderArtBound();

            BuildOrResolveRuntimeUi();
            BindUiEvents();
        }

        public void BuildOrRefreshEditorUi()
        {
            // FIRST, BEFORE ANY SLIDER EXISTS - see EnsureSliderArtBound.
            EnsureSliderArtBound();

            BuildOrResolveRuntimeUi();
            BindUiEvents();

            EnsureCurrentProfileFromState();
            RefreshRaceOptions();
            RefreshWardrobeOptions();
            SyncUiFromCurrentProfile();
        }

        public void RebuildUiFromScratch()
        {
            DestroyAllCustomizationPanelRoots();

            customizationPanelRoot = null;
            _bodyTabRoot = null;
            _hairTabRoot = null;
            _skinTabRoot = null;
            _presetsTabRoot = null;
            _raceHeaderLabel = null;
            _raceValueLabel = null;
            _hairValueLabel = null;
            _beardValueLabel = null;
            _skinToneSlider = null;
            _hairToneSlider = null;
            _eyeToneSlider = null;
            _racePrevButton = null;
            _raceNextButton = null;
            _hairPrevButton = null;
            _hairNextButton = null;
            _beardPrevButton = null;
            _beardNextButton = null;
            _resetAppearanceButton = null;
            _bodyControlSliders.Clear();
            _bodyControlValueLabels.Clear();

            BuildOrRefreshEditorUi();
        }

        public void ApplySavedProfile()
        {
            EnsureCurrentProfileFromState();
            RefreshRaceOptions();
            RefreshWardrobeOptions();
            SyncUiFromCurrentProfile();
            ApplyCurrentProfileToPreview(
                true,
                false,
                true,
                _previewAvatar != null && _previewAvatar.activeInHierarchy);
            RequestAutoFramePasses();
        }

        public string CaptureProfileJson()
        {
            CaptureCurrentProfileFromPreview();
            _currentProfile.Sanitize();
            var profileJson = CharacterAppearanceProfile.Serialize(_currentProfile);
            CharacterSelectionState.SetAppearanceProfileJson(profileJson, false);
            return profileJson;
        }

        /// <summary>
        ///     When the appearance profile has a race name, reports whether it maps to the male gender option (for name pools,
        ///     etc.).
        /// </summary>
        public bool TryGetPreviewProfilePrefersMaleGender(out bool preferMale)
        {
            preferMale = false;

            if (_currentProfile == null || string.IsNullOrWhiteSpace(_currentProfile.raceName)) return false;

            preferMale = CharacterCreatorUtility.IsMaleRaceName(_currentProfile.raceName);
            return true;
        }

        [ContextMenu("Rebuild Customization UI (Edit Mode)")]
        private void RebuildCustomizationUiFromContextMenu()
        {
            RebuildUiFromScratch();
        }

        private void TryResolveCatalog()
        {
            if (optionCatalog != null) return;

            optionCatalog = Resources.Load<CharacterAppearanceCatalog>("CharacterAppearanceCatalog");

            if (optionCatalog == null)
            {
                var catalogs = Resources.LoadAll<CharacterAppearanceCatalog>("");
                if (catalogs.Length > 0) optionCatalog = catalogs[0];
            }
        }

        private static RectTransform EnsureTabRoot(RectTransform parent, string objectName)
        {
            return CharacterCreatorUIFactory.EnsureTabRoot(parent, objectName);
        }

        private static void StripTabRootLayoutElement(RectTransform tabRoot)
        {
            CharacterCreatorUIFactory.StripTabRootLayoutElement(tabRoot);
        }

        private RectTransform ResolvePanelRectTransform()
        {
            var selfRect = transform as RectTransform;
            if (selfRect != null) return selfRect;

            if (customizationPanelRoot != null) return customizationPanelRoot.parent as RectTransform;

            return null;
        }

        private static RectTransform CreateRectTransform(string objectName, Transform parent)
        {
            return CharacterCreatorUIFactory.CreateRectTransform(objectName, parent);
        }

        private static RectTransform EnsureDirectChildRectTransform(Transform parent, string childName)
        {
            return CharacterCreatorUIFactory.EnsureDirectChildRectTransform(parent, childName);
        }

        private static RectTransform CreateRow(Transform parent, string rowName, float preferredHeight)
        {
            return CharacterCreatorUIFactory.CreateRow(parent, rowName, preferredHeight, RowSpacing);
        }

        private static TMP_Text CreateLabel(
            Transform parent,
            string objectName,
            string value,
            float fontSize,
            FontStyles fontStyle,
            float preferredWidth = -1f)
        {
            return CharacterCreatorUIFactory.CreateLabel(parent, objectName, value, fontSize, fontStyle, preferredWidth);
        }

        private Button CreateCycleButton(Transform parent, string objectName, string label, Action callback)
        {
            return CharacterCreatorUIFactory.CreateCycleButton(parent, objectName, label, callback, tabNormalTint, () => PlayUiInteractionSfx());
        }

        private static void ConfigureGenderRow(RectTransform raceRow)
        {
            if (raceRow == null) return;

            var layout = raceRow.GetComponent<HorizontalLayoutGroup>();
            if (layout == null) return;

            layout.padding = new RectOffset(0, 0, 0, 0);
            layout.childAlignment = TextAnchor.MiddleLeft;

            // THE GROUP IS OFF, so this is the figure for a pass that never runs - it is set to the one the builder
            // lays the segments out with so that switching the group back on cannot silently change the spacing.
            layout.spacing = GenderSegmentGap;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
        }

        private static void ConfigureGenderButton(Button button, string symbol)
        {
            if (button == null) return;

            button.gameObject.SetActive(true);
            button.interactable = true;

            var layout = button.GetComponent<LayoutElement>() ?? button.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = 54f;
            layout.minWidth = 54f;
            layout.preferredHeight = 34f;
            layout.flexibleWidth = 0f;

            // KEEPS REAL ART WHEN THE BUTTON HAS ANY. This used to replace whatever sprite was there with a flat
            // quad, so the gender tiles the layout assigns were discarded at runtime and the pair drew as two plain
            // coloured rectangles - the art's own glyph gone, a text symbol laid over a flat fill instead.
            var image = button.targetGraphic as Image;
            var hasArt = CharacterCreatorSurface.IsAuthored(image);
            if (image != null)
            {
                if (hasArt)
                {
                    image.color = Color.white;
                }
                else
                {
                    image.sprite = GetSolidSprite();
                    image.type = Image.Type.Sliced;
                }
            }

            var legacyText = button.GetComponentInChildren<Text>(true);
            legacyText?.gameObject.SetActive(false);

            var glyph = FindChildComponent<TMP_Text>(button.transform, "GenderGlyph");
            if (glyph == null)
            {
                var glyphRect = CreateRectTransform("GenderGlyph", button.transform);
                glyphRect.anchorMin = Vector2.zero;
                glyphRect.anchorMax = Vector2.one;
                glyphRect.offsetMin = Vector2.zero;
                glyphRect.offsetMax = Vector2.zero;

                glyph = glyphRect.gameObject.AddComponent<TextMeshProUGUI>();
                glyph.raycastTarget = false;
                glyph.textWrappingMode = TextWrappingModes.NoWrap;
            }

            // The art carries its own glyph, so the symbol is only the fallback for a button with no art.
            glyph.text = hasArt ? string.Empty : symbol;
            glyph.fontSize = 23f;
            glyph.fontStyle = FontStyles.Bold;
            glyph.alignment = TextAlignmentOptions.Center;
            glyph.enableAutoSizing = false;
            glyph.raycastTarget = false;
        }

        private Button CreateTabButton(Transform parent, string objectName, string label, Action callback)
        {
            return CharacterCreatorUIFactory.CreateTabButton(parent, objectName, label, callback, tabNormalTint, () => PlayUiInteractionSfx());
        }

        private Button CreateActionButton(Transform parent, string objectName, string label, Action callback)
        {
            return CharacterCreatorUIFactory.CreateActionButton(parent, objectName, label, callback, tabNormalTint, () => PlayUiInteractionSfx());
        }

        private static Slider CreateSlider(Transform parent, string objectName)
        {
            return CharacterCreatorUIFactory.CreateSlider(parent, objectName, SliderHitAreaHeight, SliderTrackVisualHeight, SliderHandleVisualSize);
        }

        private static void ConfigureSliderInteractionPresentation(Slider slider)
        {
            CharacterCreatorUIFactory.ConfigureSliderInteractionPresentation(slider, SliderHitAreaHeight, SliderTrackVisualHeight, SliderHandleVisualSize);
        }

        private static Sprite GetSolidSprite()
        {
            return CharacterCreatorUIFactory.GetSolidSprite();
        }

        private static RectTransform FindChildRectTransform(Transform parent, string childName)
        {
            return CharacterCreatorUIFactory.FindChildRectTransform(parent, childName);
        }

        private static T FindChildComponent<T>(Transform parent, string childName) where T : Component
        {
            return CharacterCreatorUIFactory.FindChildComponent<T>(parent, childName);
        }

        }
        }
