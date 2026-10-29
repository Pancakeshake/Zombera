using System;
using UnityEngine;
using UnityEngine.Video;

namespace Zombera.UI.Menus
{
    /// <summary>
    ///     Optional loading-screen video, spawned from a Resources prefab because the overlay is built in code and
    ///     survives scene loads, so a scene object could not feed it; the prefab keeps the clip a serialized,
    ///     Inspector-visible reference.
    ///     The slideshow keeps drawing until the first frame is decoded, so video adds no black frame or load time;
    ///     a load contains long blocking frames during which any animation here, video included, cannot advance.
    ///     Play-once by default: when the clip ends it raises <see cref="Finished" /> and the overlay destroys it,
    ///     fading into a static end image chosen by the overlay.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(VideoPlayer))]
    public sealed class LoadingScreenVideo : MonoBehaviour
    {
        public const string ResourcesPath = "UI/LoadingScreenVideo";

        [SerializeField] private VideoPlayer _videoPlayer;
        [SerializeField] private VideoClip _clip;
        [SerializeField] private bool _loop = false;
        [SerializeField] private bool _playAudio = false;
        [Range(0f, 1f)] [SerializeField] private float _audioVolume = 0.8f;
        [Tooltip("Static image faded in after a play-once video ends. Empty = hold one loading slideshow image.")]
        [SerializeField] private Texture _endImage;
        [Min(0f)] [SerializeField] private float _endImageFadeSeconds = 1.5f;

        [Tooltip(
            "THE switch for the loading-screen video. Off: the world load currently freezes for most of its " +
            "length, so the clip cannot animate there. Turn on once the load is split across frames.")]
        [SerializeField] private bool _playDuringLoad = false;

        [Tooltip("Play the clip full-screen, skippable, before a new game starts loading.")]
        [SerializeField] private bool _playAsNewGameIntro = true;

        public RenderTexture Target { get; private set; }
        public bool IsReady { get; private set; }

        private float _startedAt;
        public Texture EndImage => _endImage;
        public float EndImageFadeSeconds => _endImageFadeSeconds;

        /// <summary>Length of the configured clip in seconds, or 0 when there is none.</summary>
        public float ClipLength => _clip != null ? (float)_clip.length : 0f;

        /// <summary>Current decoded frame, or -1 when no player is available.</summary>
        public long Frame => _videoPlayer != null ? _videoPlayer.frame : -1L;

        /// <summary>Total frames in the clip, or 0 when no player is available.</summary>
        public ulong FrameCount => _videoPlayer != null ? _videoPlayer.frameCount : 0UL;

        /// <summary>The prefab's configured static end image, or null when no prefab exists.</summary>
        public static Texture ConfiguredEndImage
        {
            get
            {
                var prefab = Resources.Load<LoadingScreenVideo>(ResourcesPath);
                return prefab != null ? prefab._endImage : null;
            }
        }

        public event Action<LoadingScreenVideo> FirstFrameReady;
        public event Action<LoadingScreenVideo> Failed;
        public event Action<LoadingScreenVideo> Finished;

        /// <summary>
        ///     Instantiates the loading-screen video prefab when <c>_playDuringLoad</c> is on, and starts preparing it.
        /// </summary>
        public static LoadingScreenVideo TryCreateForLoadingScreen(Transform parent)
        {
            return TryCreate(parent, false);
        }

        /// <summary>
        ///     Instantiates the loading-screen video prefab when <c>_playAsNewGameIntro</c> is on, and starts
        ///     preparing it.
        /// </summary>
        public static LoadingScreenVideo TryCreateForIntro(Transform parent)
        {
            return TryCreate(parent, true);
        }

        /// <summary>
        ///     Loads the prefab once and applies the clip check and the requested switch before instantiating it.
        /// </summary>
        private static LoadingScreenVideo TryCreate(Transform parent, bool forIntro)
        {
            var prefab = Resources.Load<LoadingScreenVideo>(ResourcesPath);
            if (prefab == null) return null;

            if (prefab._clip == null)
            {
                Debug.LogWarning(
                    "[LoadingScreenVideo] Prefab '" + ResourcesPath + "' has no VideoClip assigned; " +
                    "the loading screen will keep using the slideshow.");
                return null;
            }

            if (forIntro ? !prefab._playAsNewGameIntro : !prefab._playDuringLoad) return null;

            var instance = Instantiate(prefab, parent, false);
            instance.Begin();
            return instance;
        }

        private void Begin()
        {
            if (_videoPlayer == null) _videoPlayer = GetComponent<VideoPlayer>();

            Target = new RenderTexture((int)_clip.width, (int)_clip.height, 0, RenderTextureFormat.Default)
            {
                name = "LoadingScreenVideo (runtime)"
            };
            Target.Create();

            _videoPlayer.playOnAwake = false;
            _videoPlayer.source = VideoSource.VideoClip;
            _videoPlayer.clip = _clip;
            _videoPlayer.renderMode = VideoRenderMode.RenderTexture;
            _videoPlayer.targetTexture = Target;
            _videoPlayer.isLooping = _loop;
            _videoPlayer.waitForFirstFrame = true;
            _videoPlayer.skipOnDrop = true;
            _videoPlayer.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            ConfigureAudio();

            _videoPlayer.prepareCompleted += HandlePrepareCompleted;
            _videoPlayer.started += HandleStarted;
            _videoPlayer.errorReceived += HandleErrorReceived;
            _videoPlayer.loopPointReached += HandleLoopPointReached;
            _videoPlayer.Prepare();
        }

        private void ConfigureAudio()
        {
            if (!_playAudio)
            {
                _videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
                return;
            }

            // Direct bypasses AudioListener.pause, which LoadingAudioGate holds for the whole load.
            _videoPlayer.audioOutputMode = VideoAudioOutputMode.Direct;
            _videoPlayer.EnableAudioTrack(0, true);
            _videoPlayer.SetDirectAudioVolume(0, _audioVolume);
        }

        private void HandlePrepareCompleted(VideoPlayer source)
        {
            source.Play();
        }

        private void HandleStarted(VideoPlayer source)
        {
            if (IsReady) return;

            IsReady = true;
            _startedAt = Time.unscaledTime;

            // One line per load, so a play-test console proves the video actually reached the screen.
            Debug.Log("[LoadingScreenVideo] first frame: " + _clip.name + " " + _clip.width + "x" + _clip.height + ", " +
                      _clip.length.ToString("0.0") + " s, loop=" + _loop + ", audio=" + _playAudio);
            FirstFrameReady?.Invoke(this);
        }

        private void HandleErrorReceived(VideoPlayer source, string message)
        {
            Debug.LogWarning("[LoadingScreenVideo] " + message + " - falling back to the slideshow.");
            Failed?.Invoke(this);
            Teardown();
        }

        private void HandleLoopPointReached(VideoPlayer source)
        {
            if (_loop) return;

            // Wall time longer than the clip means blocking load frames held the video still; that is the load, not the video.
            Debug.Log("[LoadingScreenVideo] finished: frame " + source.frame + "/" + source.frameCount + " after " +
                      (Time.unscaledTime - _startedAt).ToString("0.0") + " s wall time");

            // The overlay owns teardown: it stops the video and fades in the static end image from here.
            Finished?.Invoke(this);
        }

        /// <summary>
        ///     Releases the player and its runtime texture. Safe to call more than once.
        /// </summary>
        private void Teardown()
        {
            if (_videoPlayer != null)
            {
                _videoPlayer.prepareCompleted -= HandlePrepareCompleted;
                _videoPlayer.started -= HandleStarted;
                _videoPlayer.errorReceived -= HandleErrorReceived;
                _videoPlayer.loopPointReached -= HandleLoopPointReached;
                _videoPlayer.Stop();
                _videoPlayer.targetTexture = null;
            }

            IsReady = false;
            if (Target == null) return;

            Target.Release();
            Destroy(Target);
            Target = null;
        }

        private void OnDestroy()
        {
            Teardown();
        }
    }
}
