// Partial of LoadingScreenOverlay: the optional background video (see LoadingScreenVideo) AND the static end
// image that is held, static, after a play-once video finishes - one fade from black, no slideshow cycling.

using UnityEngine;

namespace Zombera.UI.Menus
{
    public sealed partial class LoadingScreenOverlay
    {
        private LoadingScreenVideo _video;

        /// <summary>Set by the intro so the next Show holds the configured still instead of cycling slides.</summary>
        private static bool _holdStillOnNextShow;

        private bool _endImageHeld;
        private bool _endImageFadeDone;
        private float _endImageFadeStart;
        private float _endImageFadeSeconds;
        private Color _blurBackdropRestColor = Color.white;

        private bool IsVideoShowing => _video != null && _video.IsReady;

        /// <summary>True while the video owns the background, or the static end image has replaced it.</summary>
        private bool IsBackgroundLocked => IsVideoShowing || _endImageHeld;

        private void TryStartLoadingVideo(Transform parent)
        {
            _video = LoadingScreenVideo.TryCreateForLoadingScreen(parent);
            if (_video == null) return;

            _video.FirstFrameReady += HandleLoadingVideoFirstFrame;
            _video.Failed += HandleLoadingVideoFailed;
            _video.Finished += HandleLoadingVideoFinished;
        }

        /// <summary>
        ///     Requests a held still for the next <c>Show</c>. Called by the new-game intro, whose clip is already
        ///     over by the time the world load begins.
        /// </summary>
        public static void HoldStillOnNextShow()
        {
            _holdStillOnNextShow = true;
        }

        /// <summary>
        ///     Applies a pending hold-still request. No fade here: the load's first frame can block for seconds, and
        ///     a fade would be frozen at black for its whole length.
        /// </summary>
        private void ConsumeHeldStillRequest()
        {
            if (!_holdStillOnNextShow) return;

            _holdStillOnNextShow = false;

            // When the loading video is on, it owns the background; do not cover it with a still.
            if (_video != null) return;

            HoldEndImage(LoadingScreenVideo.ConfiguredEndImage, 0f);
        }

        private void HandleLoadingVideoFirstFrame(LoadingScreenVideo video)
        {
            if (video == null || _loadingBackgroundImage == null) return;

            ReleaseLoadingBackdropTexture();
            _loadingBackgroundImage.texture = video.Target;
            ApplyLoadingAspectRatio();

            // The backdrop layer's own blur material softens this; no per-frame Blit is needed.
            if (_loadingBlurBackdrop != null) _loadingBlurBackdrop.texture = video.Target;
        }

        private void HandleLoadingVideoFailed(LoadingScreenVideo video)
        {
            StopLoadingVideo();
            ResetBackgroundCycle();
        }

        /// <summary>
        ///     The play-once clip reached its end. Its last frame is black, so hold a static image over the rest of
        ///     the load, fading it in from black.
        /// </summary>
        private void HandleLoadingVideoFinished(LoadingScreenVideo video)
        {
            if (video == null) return;

            // Read the serialized values BEFORE stopping, because stopping destroys the video component.
            var endImage = video.EndImage;
            var fadeSeconds = video.EndImageFadeSeconds;

            StopLoadingVideo();
            HoldEndImage(endImage, fadeSeconds);
        }

        /// <summary>
        ///     Freezes the background on one image until the overlay is hidden. Falls back to a single slideshow
        ///     image when no end image is configured.
        /// </summary>
        private void HoldEndImage(Texture image, float fadeSeconds)
        {
            if (image == null && _loadingTextures != null && _loadingTextures.Length > 0)
                image = _loadingTextures[UnityEngine.Random.Range(0, _loadingTextures.Length)];

            if (image == null || _loadingBackgroundImage == null) return;

            Debug.Log("[LoadingScreenOverlay] video ended; holding '" + image.name + "', fade-in " +
                      fadeSeconds.ToString("0.0") + " s");
            _endImageHeld = true;
            _endImageFadeDone = false;
            _loadingBackgroundImage.texture = image;
            ApplyLoadingAspectRatio();
            ApplyLoadingBackdropBlur();

            // Captured once here so the fade never duplicates the backdrop's resting colour constants.
            if (_loadingBlurBackdrop != null) _blurBackdropRestColor = _loadingBlurBackdrop.color;

            _endImageFadeStart = Time.unscaledTime;
            _endImageFadeSeconds = fadeSeconds;
            ApplyEndImageFade(0f);

            // Zero fade means show it now: the next Update can be a long blocked frame, which would sit on black.
            if (fadeSeconds > 0f) return;

            _endImageFadeDone = true;
            ApplyEndImageFade(1f);
        }

        /// <summary>Drives the one-shot fade-in of the held end image. Does nothing once it is complete.</summary>
        private void TickEndImageFade()
        {
            if (!_endImageHeld || _endImageFadeDone) return;

            var t = _endImageFadeSeconds <= 0f
                ? 1f
                : Mathf.Clamp01((Time.unscaledTime - _endImageFadeStart) / _endImageFadeSeconds);

            ApplyEndImageFade(t);

            if (t >= 1f) _endImageFadeDone = true;
        }

        /// <summary>
        ///     Fades only the two background RawImages. Their children - the tint and the progress UI - stay
        ///     fully visible.
        /// </summary>
        private void ApplyEndImageFade(float t)
        {
            if (_loadingBackgroundImage != null)
                _loadingBackgroundImage.color = Color.Lerp(Color.black, Color.white, t);

            if (_loadingBlurBackdrop == null) return;

            var transparentRest = new Color(
                _blurBackdropRestColor.r,
                _blurBackdropRestColor.g,
                _blurBackdropRestColor.b,
                0f);
            _loadingBlurBackdrop.color = Color.Lerp(transparentRest, _blurBackdropRestColor, t);
        }

        private void StopLoadingVideo()
        {
            if (_video == null) return;

            _video.FirstFrameReady -= HandleLoadingVideoFirstFrame;
            _video.Failed -= HandleLoadingVideoFailed;
            _video.Finished -= HandleLoadingVideoFinished;
            Destroy(_video.gameObject);
            _video = null;
        }
    }
}
