using UnityEngine;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.UI.SquadManagement
{
    /// <summary>
    ///     Which framing the studio camera uses for one render pass.
    /// </summary>
    public enum StudioFraming
    {
        /// <summary>Head-and-shoulders framing, tuned for portrait thumbnails.</summary>
        Headshot,

        /// <summary>Whole-body framing, for a consumer that has to show a garment and boots.</summary>
        FullBody
    }

    /// <summary>
    ///     Framing and render-target partial for <see cref="PortraitStudioManager" />: draws the studio avatar
    ///     into a caller-owned <see cref="RenderTexture" /> under a caller-chosen framing.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. <see cref="AlignCameraToHead" /> is hard-coded head-and-shoulders framing tuned for
    ///     portrait thumbnails - it fixes the camera 1.15 m from the head bone at a 22 degree field of view
    ///     because every consumer so far wanted a face for a card - and an equipment screen has to show a
    ///     garment and boots, so reusing the headshot framing would fill the panel with a head. This is a
    ///     SECOND alignment routine beside it, not a change to it: the headshot path is untouched, and the
    ///     only entry point here is <see cref="RenderTo" />.
    /// </remarks>
    public sealed partial class PortraitStudioManager
    {
        [Header("Full Body Framing")]
        [SerializeField] [Range(15f, 70f)] private float fullBodyFieldOfView = 32f;
        [SerializeField] private float fullBodyVerticalCenterBias = 0f;
        [SerializeField] private float fullBodyVerticalPadding = 0.04f;
        [SerializeField] private float fullBodyHorizontalPadding = 0.08f;
        [SerializeField] [Min(0.1f)] private float fullBodyMinDistance = 1f;
        [SerializeField] private float fullBodyMaxDistance = 8f;
        [SerializeField] private float fullBodyDistanceOffset = 0.05f;
        [SerializeField] private float fullBodyTopPadding = 0.06f;
        [SerializeField] private float fullBodyBottomPadding = 0.02f;

        /// <summary>
        ///     Renders the studio avatar into <paramref name="target" /> with the requested framing and reports
        ///     whether anything visible was actually drawn.
        /// </summary>
        /// <remarks>
        ///     <paramref name="target" /> is assigned BEFORE the camera is aligned, because the framing helper
        ///     resolves the camera aspect from its <c>targetTexture</c> - fitting against a different aspect
        ///     frames the subject for a frame it is never drawn into. The previous target is restored in a
        ///     <c>finally</c>, so the studio camera is never left pointing at a consumer's render target, not
        ///     even when <c>Camera.Render</c> throws.
        /// </remarks>
        public bool RenderTo(RenderTexture target, StudioFraming framing)
        {
            if (target == null || studioCamera == null || studioAvatar == null) return false;

            var previousTarget = studioCamera.targetTexture;
            try
            {
                studioCamera.targetTexture = target;

                if (framing == StudioFraming.FullBody)
                    AlignCameraToFullBody();
                else
                    AlignCameraToHead();

                EnsureStudioAvatarLayers();

                var wasEnabled = studioCamera.enabled;
                studioCamera.enabled = true;
                studioCamera.Render();
                studioCamera.enabled = wasEnabled;

                return HasVisibleStudioRenderers();
            }
            finally
            {
                studioCamera.targetTexture = previousTarget;
            }
        }

        /// <summary>
        ///     The studio's own unit-key rule, published so a consumer can tell whether a
        ///     <see cref="PortraitStudioRenderResult" /> belongs to the unit it is displaying.
        /// </summary>
        /// <remarks>
        ///     Delegates to the private <c>ResolveUnitKey</c> rather than restating the rule, so the two cannot
        ///     drift: a consumer comparing keys must match exactly what <c>RefreshPortraitFromUnit</c> used.
        /// </remarks>
        public static string ResolveUnitKeyFor(GameObject unitRoot)
        {
            return ResolveUnitKey(unitRoot);
        }

        private void AlignCameraToFullBody()
        {
            if (studioCamera == null || studioAvatar == null) return;

            // The avatar faces along ResolvePortraitForward, so the camera belongs in FRONT of it looking
            // back - the opposite direction. Rotation is set here and not by the helper, which solves a
            // distance for the camera's CURRENT rotation and deliberately never touches it.
            var forward = ResolvePortraitForward(null, studioAvatar.transform);
            studioCamera.transform.rotation = Quaternion.LookRotation(-forward, Vector3.up);

            // Set before fitting: the solve reads fieldOfView to convert the subject's bounds into a distance.
            studioCamera.fieldOfView = fullBodyFieldOfView;

            // A false return means no enabled child renderer reports measurable bounds. HasVisibleStudioRenderers
            // tests that same predicate, so RenderTo reports the same failure and the caller hides the preview
            // instead of showing whatever the camera was left pointing at from the previous framing.
            CharacterCreatorCameraHelper.TryFitPreviewCamera(
                studioAvatar.gameObject,
                studioCamera,
                fullBodyVerticalCenterBias,
                fullBodyVerticalPadding,
                fullBodyHorizontalPadding,
                fullBodyMinDistance,
                fullBodyMaxDistance,
                fullBodyDistanceOffset,
                fullBodyTopPadding,
                fullBodyBottomPadding);
        }
    }
}
