using System.Collections;
using UnityEngine;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     Applies the player's saved settings once at startup, before the first scene presents.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS HAS TO EXIST. Without it the settings page has no effect on a normal launch: values were only
    ///     pushed when someone opened the page and pressed Apply, so a saved frame cap or quality tier was ignored
    ///     until the player visited the very screen they had already configured. The file would be read, believed,
    ///     and never acted on.
    ///     </para>
    ///     <para>
    ///     WHY IT DEFERS BY SEVERAL FRAMES. <c>GameManager.ApplyStartupFramePacing</c> deliberately forces v-sync off
    ///     and sets its own target frame rate for a predictable startup, and it runs during the same startup window
    ///     as this component. Applying immediately would simply be overwritten by it, so the wait lets that startup
    ///     policy finish and then restores the player's explicit choice on top - the ordering that makes "saved
    ///     setting" mean what a player expects it to mean.
    ///     </para>
    ///     <para>
    ///     Lives on the GameManager object, which is <c>DontDestroyOnLoad</c>, so it runs exactly once per launch
    ///     rather than once per scene load.
    ///     </para>
    /// </remarks>
    [DefaultExecutionOrder(1000)]
    public sealed class GameSettingsBootstrap : MonoBehaviour
    {
        [Tooltip("Frames to wait before applying, so startup frame pacing has already run.")]
        [SerializeField] private int startupDeferFrames = 3;

        [Tooltip("Logs the settings that were applied at startup.")]
        [SerializeField] private bool logAppliedSettings = true;

        private void Start()
        {
            // A frame-rate or quality change during the first frames would fight the loading screen's own pacing,
            // so this waits rather than applying inside Awake.
            StartCoroutine(ApplyAfterStartupPacing());
        }

        private IEnumerator ApplyAfterStartupPacing()
        {
            var frames = Mathf.Max(1, startupDeferFrames);
            for (var i = 0; i < frames; i++)
                yield return null;

            ApplyNow();
        }

        /// <summary>
        ///     Reads the saved settings and pushes them into the engine. Safe to call at any time.
        /// </summary>
        public void ApplyNow()
        {
            var settings = GameSettings.Load();
            settings.Apply();

            if (!logAppliedSettings) return;

            Debug.Log("[GameSettingsBootstrap] Applied saved settings: quality=" + settings.QualityLevel +
                      ", vsync=" + settings.VSync +
                      ", targetFrameRate=" + settings.TargetFrameRate +
                      ", masterVolume=" + settings.MasterVolume.ToString("0.00") +
                      ", textScale=" + settings.TextScale.ToString("0.00") +
                      (settings.HasResolutionChoice
                          ? ", resolution=" + settings.ResolutionWidth + "x" + settings.ResolutionHeight
                          : ", resolution=display default") +
                      " (" + GameSettings.FilePath + ").",
                this);
        }
    }
}
