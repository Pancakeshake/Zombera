using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     The player's real settings: the values the game reads, the defaults it ships with, where they persist,
    ///     and how they are pushed into Unity.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. The settings page previously built its rows from a hardcoded sample list and its Apply
    ///     button logged "Settings Applied and Saved" without touching a single Unity system - so every control moved
    ///     and nothing happened, and the message told the player otherwise. This type is the missing half: one place
    ///     that owns the values, so a row, a save file and a quality level cannot drift apart.
    ///     </para>
    ///     <para>
    ///     DELIBERATELY PLAIN C#. No MonoBehaviour, so it can be read and written from an editor test without a
    ///     scene, and so an accidental domain reload cannot take the player's settings with it. The file on disk is
    ///     the state; this object is a view of it.
    ///     </para>
    ///     <para>
    ///     ONLY WHAT CAN ACTUALLY BE APPLIED IS STORED. There is no per-bus audio value because the project ships no
    ///     AudioMixer to receive it, and no input binding because the first-party code owns no InputActionAsset. A
    ///     stored value that nothing reads is indistinguishable from a bug.
    ///     </para>
    /// </remarks>
    [Serializable]
    public sealed class GameSettings
    {
        /// <summary>File name under <see cref="Application.persistentDataPath" />.</summary>
        public const string FileName = "settings.json";

        // ---- Shipped defaults. Reset reads these, so "reset" and "first launch" cannot disagree. ----

        public const int DefaultQualityLevel = 1;      // the "PC" tier when both are present
        public const int DefaultFullscreenMode = 0;    // exclusive fullscreen
        public const int DefaultVSync = 1;             // on: tearing is more visible than a frame of latency here
        public const int DefaultTargetFrameRate = 0;   // 0 = uncapped; VSync already governs
        public const float DefaultMasterVolume = 0.8f;
        public const float DefaultTextScale = 1f;

        // ---- General tab defaults ----
        public const int DefaultLanguage = 0;              // index 0 is English
        public const int DefaultDisplayHints = 1;
        public const int DefaultShowTutorials = 1;
        public const int DefaultAutosave = 1;
        public const float DefaultAutosaveInterval = 5f;   // minutes
        public const float DefaultFieldOfView = 90f;
        public const float DefaultScreenShake = 0.75f;     // 0..1
        public const int DefaultMotionBlur = 1;
        public const int DefaultSubtitles = 1;
        public const int DefaultSubtitleSize = 1;          // index 1 is Medium
        public const int DefaultBloodAndGore = 1;          // index 1 is Reduced
        public const int DefaultStreamerMode = 0;

        public const float MinFieldOfView = 60f;
        public const float MaxFieldOfView = 110f;
        public const float MinAutosaveInterval = 1f;
        public const float MaxAutosaveInterval = 30f;

        /// <summary>Subtitle size steps, matching the reference art's Small / Medium / Large.</summary>
        public static readonly string[] SubtitleSizeOptions = { "Small", "Medium", "Large" };

        /// <summary>Blood and gore steps, matching the reference art's Off / Reduced / Full.</summary>
        public static readonly string[] BloodAndGoreOptions = { "Off", "Reduced", "Full" };

        /// <summary>Frame-rate choices offered in the UI. 0 means "unlimited".</summary>
        public static readonly int[] FrameRateOptions = { 0, 30, 60, 90, 120, 144, 165, 240 };

        // ---- Values ----

        public int QualityLevel = DefaultQualityLevel;
        public int FullscreenMode = DefaultFullscreenMode;
        public int VSync = DefaultVSync;
        public int TargetFrameRate = DefaultTargetFrameRate;
        public float MasterVolume = DefaultMasterVolume;
        public float TextScale = DefaultTextScale;

        public int Language = DefaultLanguage;
        public int DisplayHints = DefaultDisplayHints;
        public int ShowTutorials = DefaultShowTutorials;
        public int Autosave = DefaultAutosave;
        public float AutosaveInterval = DefaultAutosaveInterval;
        public float FieldOfView = DefaultFieldOfView;
        public float ScreenShake = DefaultScreenShake;
        public int MotionBlur = DefaultMotionBlur;
        public int Subtitles = DefaultSubtitles;
        public int SubtitleSize = DefaultSubtitleSize;
        public int BloodAndGore = DefaultBloodAndGore;
        public int StreamerMode = DefaultStreamerMode;

        /// <summary>Width/height the player chose, or 0 to mean "leave the display alone".</summary>
        public int ResolutionWidth;
        public int ResolutionHeight;

        /// <summary>True when the stored resolution is a real choice rather than the "current display" default.</summary>
        public bool HasResolutionChoice => ResolutionWidth > 0 && ResolutionHeight > 0;

        // ---- Resolution options, resolved from the display rather than hardcoded ----

        /// <summary>
        ///     Resolutions the player can pick, largest first, with the display's current mode always present.
        /// </summary>
        /// <remarks>
        ///     Taken from <see cref="Screen.resolutions" /> instead of a literal list: a hardcoded
        ///     "1920x1080 / 2560x1440 / 3840x2160" offers modes the monitor may not support and hides the one it is
        ///     actually running at, which is the option a player most often wants back.
        /// </remarks>
        public static List<Vector2Int> BuildResolutionOptions()
        {
            var options = new List<Vector2Int>(32);

            var modes = Screen.resolutions;
            if (modes != null)
            {
                for (var i = 0; i < modes.Length; i++)
                {
                    var size = new Vector2Int(modes[i].width, modes[i].height);
                    if (size.x <= 0 || size.y <= 0) continue;
                    if (options.Contains(size)) continue;
                    options.Add(size);
                }
            }

            if (options.Count == 0)
            {
                // Headless or a display that reports nothing: the current resolution is the only honest choice.
                options.Add(new Vector2Int(Screen.width, Screen.height));
            }

            options.Sort((a, b) => (b.x * b.y).CompareTo(a.x * a.y));
            return options;
        }

        // ---- Persistence ----

        public static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        /// <summary>
        ///     Loads the player's settings, falling back to defaults when there is nothing saved or the file cannot
        ///     be read.
        /// </summary>
        /// <remarks>
        ///     A corrupt or partially-written file must never leave the game unplayable, so any failure is reported
        ///     and then ignored in favour of defaults. Losing preferences is recoverable; failing to start is not.
        /// </remarks>
        public static GameSettings Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new GameSettings();

                var json = File.ReadAllText(FilePath);
                if (string.IsNullOrWhiteSpace(json)) return new GameSettings();

                var loaded = JsonUtility.FromJson<GameSettings>(json);
                if (loaded == null) return new GameSettings();

                loaded.Clamp();
                return loaded;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GameSettings] Could not read '" + FilePath + "' (" + e.GetType().Name +
                                 "); using defaults.");
                return new GameSettings();
            }
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GameSettings] Could not write '" + FilePath + "' (" + e.GetType().Name +
                                 "); settings will not persist.");
            }
        }

        /// <summary>Returns every value to its shipped default.</summary>
        public void ResetToDefaults()
        {
            QualityLevel = DefaultQualityLevel;
            FullscreenMode = DefaultFullscreenMode;
            VSync = DefaultVSync;
            TargetFrameRate = DefaultTargetFrameRate;
            MasterVolume = DefaultMasterVolume;
            TextScale = DefaultTextScale;
            ResolutionWidth = 0;
            ResolutionHeight = 0;

            Language = DefaultLanguage;
            DisplayHints = DefaultDisplayHints;
            ShowTutorials = DefaultShowTutorials;
            Autosave = DefaultAutosave;
            AutosaveInterval = DefaultAutosaveInterval;
            FieldOfView = DefaultFieldOfView;
            ScreenShake = DefaultScreenShake;
            MotionBlur = DefaultMotionBlur;
            Subtitles = DefaultSubtitles;
            SubtitleSize = DefaultSubtitleSize;
            BloodAndGore = DefaultBloodAndGore;
            StreamerMode = DefaultStreamerMode;
        }

        /// <summary>
        ///     Forces every value back into a range the runtime can accept.
        /// </summary>
        /// <remarks>
        ///     Applied after loading as well as after UI edits: a settings file can be hand-edited, and an out-of-range
        ///     quality index would otherwise be passed straight to Unity.
        /// </remarks>
        public void Clamp()
        {
            var qualityCount = Mathf.Max(1, QualitySettings.names.Length);
            QualityLevel = Mathf.Clamp(QualityLevel, 0, qualityCount - 1);
            FullscreenMode = Mathf.Clamp(FullscreenMode, 0, 1);
            VSync = Mathf.Clamp(VSync, 0, 1);
            MasterVolume = Mathf.Clamp01(MasterVolume);
            TextScale = Mathf.Clamp(TextScale, MinimumTextScale, MaximumTextScale);

            DisplayHints = Mathf.Clamp(DisplayHints, 0, 1);
            ShowTutorials = Mathf.Clamp(ShowTutorials, 0, 1);
            Autosave = Mathf.Clamp(Autosave, 0, 1);
            AutosaveInterval = Mathf.Clamp(AutosaveInterval, MinAutosaveInterval, MaxAutosaveInterval);
            FieldOfView = Mathf.Clamp(FieldOfView, MinFieldOfView, MaxFieldOfView);
            ScreenShake = Mathf.Clamp01(ScreenShake);
            MotionBlur = Mathf.Clamp(MotionBlur, 0, 1);
            Subtitles = Mathf.Clamp(Subtitles, 0, 1);
            SubtitleSize = Mathf.Clamp(SubtitleSize, 0, SubtitleSizeOptions.Length - 1);
            BloodAndGore = Mathf.Clamp(BloodAndGore, 0, BloodAndGoreOptions.Length - 1);
            StreamerMode = Mathf.Clamp(StreamerMode, 0, 1);

            // A stored resolution that outgrew the display would open a window larger than the screen.
            if (HasResolutionChoice)
            {
                var supported = BuildResolutionOptions();
                if (!supported.Contains(new Vector2Int(ResolutionWidth, ResolutionHeight)))
                {
                    ResolutionWidth = 0;
                    ResolutionHeight = 0;
                }
            }
        }

        public const float MinimumTextScale = 0.85f;
        public const float MaximumTextScale = 1.4f;

        // ---- Application to the engine ----

        /// <summary>
        ///     Pushes every value into the systems that own them. Safe to call at any time, and safe to call twice.
        /// </summary>
        /// <remarks>
        ///     Ordered so the cheap, always-valid state lands first. Resolution is applied through
        ///     <see cref="Screen.SetResolution" /> only when the player has actually chosen one, so a first launch
        ///     never resizes a window the player deliberately sized.
        /// </remarks>
        public void Apply()
        {
            Clamp();

            QualitySettings.SetQualityLevel(QualityLevel, true);

            QualitySettings.vSyncCount = VSync;
            Application.targetFrameRate = TargetFrameRate;

            if (HasResolutionChoice)
                Screen.SetResolution(ResolutionWidth, ResolutionHeight, ResolveFullscreenMode());

            // The project has no AudioMixer, so the listener is the master bus. One honest lever beats several
            // decorative ones that move nothing.
            AudioListener.volume = MasterVolume;

            ApplyTextScale(TextScale);

            ApplyFieldOfView(FieldOfView);

            Current = this;
        }

        /// <summary>
        ///     The most recently loaded or applied settings, so gameplay can read a value without owning a file.
        /// </summary>
        /// <remarks>
        ///     Several General-tab values have no consumer yet - hints, tutorials, autosave, subtitles, blood and gore
        ///     and streamer mode are persisted and clamped but nothing reads them, because the tutorial, dialogue and
        ///     save subsystems that would do so do not exist. They are stored now so that the shipped defaults and
        ///     the page agree, and so wiring one later is a single read here rather than a settings migration. Field
        ///     of view is the exception: it has a real consumer today, below.
        /// </remarks>
        public static GameSettings Current { get; private set; }

        /// <summary>Pushes the field of view onto every enabled camera, which is the only FOV the game has.</summary>
        public static void ApplyFieldOfView(float fieldOfView)
        {
            var cameras = Camera.allCameras;
            if (cameras == null) return;

            for (var i = 0; i < cameras.Length; i++)
            {
                var cam = cameras[i];
                if (cam == null) continue;
                if (!cam.orthographic) cam.fieldOfView = fieldOfView;
            }
        }

        private FullScreenMode ResolveFullscreenMode() =>
            FullscreenMode == 1 ? FullScreenMode.Windowed : FullScreenMode.ExclusiveFullScreen;

        /// <summary>
        ///     Scales every canvas that opts in, for the accessibility text-size setting.
        /// </summary>
        /// <remarks>
        ///     Drives <c>CanvasScaler.referenceResolution</c> rather than font sizes: changing each text component
        ///     would miss runtime-built labels, whereas the scaler is what every canvas already routes through, so
        ///     one change moves all of them together and keeps their relative sizes.
        /// </remarks>
        public static void ApplyTextScale(float scale)
        {
            var scalers = UnityEngine.Object.FindObjectsByType<UnityEngine.UI.CanvasScaler>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            for (var i = 0; i < scalers.Length; i++)
            {
                var scaler = scalers[i];
                if (scaler == null) continue;

                if (!_baseReferenceResolutions.TryGetValue(scaler, out var baseResolution))
                {
                    baseResolution = scaler.referenceResolution;
                    _baseReferenceResolutions[scaler] = baseResolution;
                }

                if (baseResolution.x <= 0f || baseResolution.y <= 0f) continue;

                scaler.referenceResolution = new Vector2(
                    Mathf.Round(baseResolution.x / Mathf.Max(0.01f, scale)),
                    Mathf.Round(baseResolution.y / Mathf.Max(0.01f, scale)));
            }
        }

        /// <summary>
        ///     Each scaler's authored reference resolution, remembered so repeated scale changes compound from the
        ///     original rather than from the previous result - which would otherwise drift further every time the
        ///     player nudged the slider.
        /// </summary>
        private static readonly Dictionary<UnityEngine.UI.CanvasScaler, Vector2> _baseReferenceResolutions = new();
    }
}
