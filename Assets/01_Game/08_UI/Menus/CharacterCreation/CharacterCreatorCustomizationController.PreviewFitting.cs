using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Frames the preview avatar inside the preview panel: solves the preview camera distance from the
    ///     subject's real bounds, and reports the aspect ratio the preview render texture should use.
    /// </summary>
    public sealed partial class CharacterCreatorCustomizationController
    {
        [Header("Preview Framing")]
        [Tooltip(
            "Re-solve the preview camera distance from the avatar's built bounds. Without this the preview stays on " +
            "its authored camera transform, which crops the feet and drifts whenever the window aspect changes.")]
        [FormerlySerializedAs("autoFramePreviewCamera")]
        [SerializeField]
        private bool fitPreviewCameraToAvatar = true;

        [Tooltip("Fraction of the subject's half-height kept clear below the feet.")]
        [Range(0f, 0.6f)]
        [SerializeField]
        private float previewFitBottomPadding = 0.20f;

        [Tooltip("Fraction of the subject's half-height kept clear above the head.")]
        [Range(0f, 0.6f)]
        [SerializeField]
        private float previewFitTopPadding = 0.20f;

        [Tooltip("Extra width margin. Only binds on unusually narrow preview panels; the subject's height usually wins.")]
        [Range(0f, 0.8f)]
        [SerializeField]
        private float previewFitHorizontalPadding = 0.06f;

        [Tooltip("Aspect ratio assumed when the preview display rect is not measurable yet.")]
        [Min(0.1f)]
        [SerializeField]
        private float previewPanelFallbackAspect = 1f;

        [Min(0.01f)] private const float AspectEpsilon = 0.001f;

        /// <summary>
        ///     Small extra distance past the exact fit. The corner solve is already exact, so this stays tiny —
        ///     it only buys a sliver of margin against the subject's bounds changing between frames.
        /// </summary>
        private const float PreviewDistanceOffset = 0.06f;

        /// <summary>
        ///     Resolved on demand. Cached because <see cref="CharacterCreatorRefs" /> is the same component the
        ///     creator controller wires, so the display is normally present already.
        /// </summary>
        private RawImage previewDisplayOverride;

        /// <summary>
        ///     Width divided by height of the live preview display, or the fallback aspect when the panel is not
        ///     laid out yet. The preview render texture is matched to this so the square texture is not stretched
        ///     into a wider panel (which squashes the avatar horizontally).
        /// </summary>
        public float PreviewPanelAspect
        {
            get
            {
                if (TryGetPreviewDisplaySize(out var size)) return size.x / size.y;

                return Mathf.Max(0.1f, previewPanelFallbackAspect);
            }
        }

        /// <summary>
        ///     True once the preview display has a measurable on-screen size.
        /// </summary>
        public bool HasMeasurablePreviewDisplaySize => TryGetPreviewDisplaySize(out _);

        public void SetFitPreviewCameraToAvatar(bool enabled)
        {
            if (fitPreviewCameraToAvatar == enabled) return;

            fitPreviewCameraToAvatar = enabled;
            if (enabled) RequestAutoFramePasses();
        }

        /// <summary>
        ///     Asks for framing passes on the next frames. Used when something outside this component changes the
        ///     frame — e.g. the preview render texture being resized to the panel's aspect, which changes the
        ///     camera's horizontal field of view.
        /// </summary>
        public void RequestPreviewRefit()
        {
            if (!fitPreviewCameraToAvatar) return;

            _remainingAutoFramePasses = Mathf.Max(_remainingAutoFramePasses, Mathf.Max(1, PostApplyRefitFrames));
        }

        /// <summary>
        ///     Solves the preview camera so the whole avatar fits the frame. Safe to call before the UMA mesh
        ///     exists — it reports false and the refit pass retries on later frames.
        /// </summary>
        private bool FitPreviewCameraNow()
        {
            return CharacterCreatorCameraHelper.TryFitPreviewCamera(
                _previewAvatar,
                TryResolvePreviewCamera(),
                PreviewVerticalCenterBias,
                PreviewVerticalPadding,
                previewFitHorizontalPadding,
                MinPreviewDistance,
                MaxPreviewDistance,
                PreviewDistanceOffset,
                previewFitTopPadding,
                previewFitBottomPadding);
        }

        private bool TryGetPreviewDisplaySize(out Vector2 size)
        {
            size = default;

            var display = ResolvePreviewDisplay();
            if (display == null) return false;

            var displayRect = display.rectTransform;
            if (displayRect == null) return false;

            size = displayRect.rect.size;
            if (size.x <= AspectEpsilon || size.y <= AspectEpsilon) return false;

            return true;
        }

        private RawImage ResolvePreviewDisplay()
        {
            if (previewDisplayOverride != null) return previewDisplayOverride;

            var refs = GetComponent<CharacterCreatorRefs>();
            if (refs != null && refs.previewDisplay != null)
            {
                previewDisplayOverride = refs.previewDisplay;
                return previewDisplayOverride;
            }

            // Last resort: the display sits under the preview region. Searching by that name keeps this
            // independent of whichever controller owns the reference wiring.
            var previewRegion = transform.Find("Content/PreviewRegion") ?? transform.Find("PreviewRegion");
            if (previewRegion == null) return null;

            previewDisplayOverride = previewRegion.GetComponentInChildren<RawImage>(true);
            return previewDisplayOverride;
        }
    }
}
