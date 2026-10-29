using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using UnityEngine.UI;

namespace Zombera.UI.Menus
{
    /// <summary>
    ///     Plays the configured clip full-screen and skippable before a new game starts loading. It exists because the
    ///     world load itself renders only a handful of frames, so a video cannot animate once the load is running.
    /// </summary>
    public sealed class NewGameIntro : MonoBehaviour
    {
        private static NewGameIntro _playing;

        private Action _onComplete;
        private GameObject _root;
        private LoadingScreenVideo _video;
        private RawImage _videoImage;
        private AspectRatioFitter _aspectFitter;
        private float _startedAt;
        private float _clipLength;
        private bool _firstFrameSeen;
        private long _lastFrame;
        private float _lastFrameAdvanceAt;
        private bool _clipFinished;
        private bool _completed;

        /// <summary>True from a successful <see cref="TryPlay" /> until the intro completes.</summary>
        public static bool IsPlaying => _playing != null;

        /// <summary>
        ///     Starts the intro. Returns false when no playable intro is configured, so the caller can start the game
        ///     immediately. A second request while one is running is ignored and returns true.
        /// </summary>
        public static bool TryPlay(Action onComplete)
        {
            if (IsPlaying) return true;

            var root = new GameObject("NewGameIntro");
            var intro = root.AddComponent<NewGameIntro>();

            if (!intro.Build(root, onComplete))
            {
                Destroy(root);
                return false;
            }

            _playing = intro;
            return true;
        }

        /// <summary>Completes the running intro as skipped. Safe when no intro is playing.</summary>
        public static void Skip()
        {
            if (_playing == null) return;

            _playing.Complete(NewGameIntroStep.Skipped);
        }

        private bool Build(GameObject root, Action onComplete)
        {
            _root = root;
            BuildCanvas(root);
            var rawImage = BuildVideoImage(root.transform);
            _aspectFitter = rawImage.GetComponent<AspectRatioFitter>();

            var video = LoadingScreenVideo.TryCreateForIntro(root.transform);
            if (video == null) return false;

            _video = video;
            _videoImage = rawImage;
            _onComplete = onComplete;
            _startedAt = Time.unscaledTime;
            _clipLength = video.ClipLength;

            video.FirstFrameReady += HandleFirstFrameReady;
            video.Finished += HandleFinished;
            video.Failed += HandleFailed;
            return true;
        }

        private static void BuildCanvas(GameObject root)
        {
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = ZomberaCanvasLayer.Loading;

            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            root.AddComponent<GraphicRaycaster>();

            var background = CreateFullScreenChild(root.transform, "Background");
            var backgroundImage = background.AddComponent<Image>();
            backgroundImage.color = Color.black;
            backgroundImage.raycastTarget = true;
        }

        private static RawImage BuildVideoImage(Transform parent)
        {
            var videoObject = CreateFullScreenChild(parent, "Video");

            var rawImage = videoObject.AddComponent<RawImage>();
            rawImage.raycastTarget = false;
            rawImage.enabled = false;

            var fitter = videoObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            return rawImage;
        }

        private static GameObject CreateFullScreenChild(Transform parent, string objectName)
        {
            var child = new GameObject(objectName);
            child.transform.SetParent(parent, false);

            var rect = child.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return child;
        }

        private void Update()
        {
            if (_completed) return;

            var now = Time.unscaledTime;
            TrackFrameAdvance(now);
            var step = NewGameIntroTiming.Evaluate(now - _startedAt, _firstFrameSeen, _clipFinished,
                AnySkipInputThisFrame(), _clipLength, now - _lastFrameAdvanceAt);
            if (step == NewGameIntroStep.Continue) return;

            Complete(step);
        }

        /// <summary>
        ///     Records when the decoded frame last changed. Before the first frame there is nothing to compare, so the
        ///     clock keeps resetting and only the first-frame timeout can fire.
        /// </summary>
        private void TrackFrameAdvance(float now)
        {
            var frame = _video != null ? _video.Frame : -1L;

            if (!_firstFrameSeen)
            {
                _lastFrame = frame;
                _lastFrameAdvanceAt = now;
                return;
            }

            if (frame == _lastFrame) return;

            _lastFrame = frame;
            _lastFrameAdvanceAt = now;
        }

        private void HandleFirstFrameReady(LoadingScreenVideo video)
        {
            _firstFrameSeen = true;
            if (video == null || _videoImage == null) return;

            _videoImage.texture = video.Target;
            ApplyVideoAspect(video.Target);
            _videoImage.enabled = true;
        }

        private void ApplyVideoAspect(Texture texture)
        {
            if (_aspectFitter == null || texture == null || texture.height <= 0) return;

            _aspectFitter.aspectRatio = texture.width / (float)texture.height;
        }

        private void HandleFinished(LoadingScreenVideo video)
        {
            _clipFinished = true;
        }

        private void HandleFailed(LoadingScreenVideo video)
        {
            Complete(NewGameIntroStep.TimedOut);
        }

        private static bool AnySkipInputThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.anyKey.wasPressedThisFrame) return true;

            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
                return true;

            var gamepad = Gamepad.current;
            return gamepad != null &&
                   (gamepad.startButton.wasPressedThisFrame || gamepad.buttonSouth.wasPressedThisFrame);
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.anyKeyDown;
#else
            return false;
#endif
        }

        private void Complete(NewGameIntroStep step)
        {
            if (_completed) return;

            _completed = true;
            var message = "[NewGameIntro] " + step + " at frame " + CurrentFrame() + "/" + CurrentFrameCount() +
                          " after " + (Time.unscaledTime - _startedAt).ToString("0.0") + " s";
            if (step == NewGameIntroStep.Stalled || step == NewGameIntroStep.TimedOut) Debug.LogWarning(message);
            else Debug.Log(message);

            // The world load starts from the callback below, and its first frame can block for seconds. Hold a still
            // now so that frame is not a frozen black screen.
            LoadingScreenOverlay.HoldStillOnNextShow();
            _playing = null;

            if (_root != null) Destroy(_root);

            // Invoke last, after the state is cleared, so a throwing callback cannot leave IsPlaying stuck.
            var callback = _onComplete;
            _onComplete = null;
            callback?.Invoke();
        }

        private long CurrentFrame()
        {
            return _video != null ? _video.Frame : 0L;
        }

        private ulong CurrentFrameCount()
        {
            return _video != null ? _video.FrameCount : 0UL;
        }

        private void OnDestroy()
        {
            // Scene unload safety: do not invoke the callback, but never leave IsPlaying stuck on a dead instance.
            if (_playing == this) _playing = null;
        }
    }
}
