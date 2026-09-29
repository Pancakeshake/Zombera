using System.Collections.Generic;
using UnityEngine;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     Builds the settings catalogue from what the runtime can actually offer.
    /// </summary>
    /// <remarks>
    ///     WHY THE CATALOGUE IS BUILT AT RUNTIME RATHER THAN AUTHORED. Option lists have to come from the machine:
    ///     quality tiers from <c>QualitySettings.names</c> and resolutions from <c>Screen.resolutions</c>. The
    ///     previous version hardcoded "1920x1080 / 2560x1440 / 3840x2160", which offers modes a monitor may not
    ///     support and omits the one it is currently running at - the option a player most often wants back.
    ///     <para>
    ///         Rows are only listed for settings this build can genuinely apply. There is no Controls section,
    ///         because the first-party code owns no InputActionAsset to rebind, and no per-bus volume rows, because
    ///         there is no AudioMixer to receive them.
    ///     </para>
    /// </remarks>
    public partial class SettingsPageController
    {
        private static List<SettingItemData> BuildSettingsCatalog()
        {
            var catalog = new List<SettingItemData>(32);

            AddGeneral(catalog);
            AddGraphics(catalog);
            AddAudio(catalog);
            AddAccessibility(catalog);

            return catalog;
        }

        // ---- Row builders. One place per widget type keeps each row a single line and the types consistent. ----

        private static void AddToggle(List<SettingItemData> c, SettingId id, SettingCategory cat, string title,
                                      string description, float defaultValue)
        {
            c.Add(new SettingItemData
            {
                Key = id,
                Title = title,
                Description = description,
                Category = cat,
                Type = SettingType.Toggle,
                DefaultValue = defaultValue
            });
        }

        private static void AddDropdown(List<SettingItemData> c, SettingId id, SettingCategory cat, string title,
                                        string description, List<string> options, float defaultIndex)
        {
            c.Add(new SettingItemData
            {
                Key = id,
                Title = title,
                Description = description,
                Category = cat,
                Type = SettingType.Dropdown,
                Options = options,
                DefaultValue = defaultIndex
            });
        }

        private static void AddSegmented(List<SettingItemData> c, SettingId id, SettingCategory cat, string title,
                                         string description, List<string> options, float defaultIndex)
        {
            c.Add(new SettingItemData
            {
                Key = id,
                Title = title,
                Description = description,
                Category = cat,
                Type = SettingType.Segmented,
                Options = options,
                DefaultValue = defaultIndex
            });
        }

        private static void AddSlider(List<SettingItemData> c, SettingId id, SettingCategory cat, string title,
                                      string description, float min, float max, float defaultValue,
                                      string suffix = "", float displayScale = 1f, bool wholeNumbers = true)
        {
            c.Add(new SettingItemData
            {
                Key = id,
                Title = title,
                Description = description,
                Category = cat,
                Type = SettingType.Slider,
                MinValue = min,
                MaxValue = max,
                DefaultValue = defaultValue,
                ValueSuffix = suffix,
                ValueDisplayScale = displayScale,
                WholeNumbers = wholeNumbers
            });
        }

        /// <summary>
        ///     The General tab, in the order the reference art lists it.
        /// </summary>
        /// <remarks>
        ///     MOST OF THESE PERSIST WITHOUT A CONSUMER YET. Hints, tutorials, autosave, subtitles, blood and gore
        ///     and streamer mode are stored, clamped and reset like every other setting, but the tutorial, dialogue
        ///     and save subsystems that would read them do not exist. They are listed because the reference design
        ///     ships them and a player expects to find them; field of view is applied for real, and the rest are
        ///     readable from <see cref="GameSettings.Current" /> the moment a consumer lands.
        /// </remarks>
        private static void AddGeneral(List<SettingItemData> catalog)
        {
            var cat = SettingCategory.General;

            // Only English ships. A one-option list is honest about there being no localisation yet; inventing
            // languages that change nothing would be the row-that-moves-nothing the rest of this file avoids.
            AddDropdown(catalog, SettingId.Language, cat, "Language",
                "Text language.", new List<string> { "English" }, GameSettings.DefaultLanguage);

            AddToggle(catalog, SettingId.DisplayHints, cat, "Display Hints",
                "Show contextual hints during play.", GameSettings.DefaultDisplayHints);

            AddToggle(catalog, SettingId.ShowTutorials, cat, "Show Tutorials",
                "Play tutorial prompts the first time a system is used.", GameSettings.DefaultShowTutorials);

            AddToggle(catalog, SettingId.Autosave, cat, "Autosave",
                "Save automatically at a fixed interval.", GameSettings.DefaultAutosave);

            AddSlider(catalog, SettingId.AutosaveInterval, cat, "Autosave Interval",
                "Minutes between automatic saves.",
                GameSettings.MinAutosaveInterval, GameSettings.MaxAutosaveInterval,
                GameSettings.DefaultAutosaveInterval, " minutes");

            AddSlider(catalog, SettingId.FieldOfView, cat, "Field of View (FOV)",
                "Camera field of view in degrees.",
                GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView,
                GameSettings.DefaultFieldOfView);

            // Stored 0..1, shown as a percentage - the scale is what keeps the stored value the honest one.
            AddSlider(catalog, SettingId.ScreenShake, cat, "Screen Shake",
                "Strength of camera shake.",
                0f, 1f, GameSettings.DefaultScreenShake, "%", 100f);

            AddToggle(catalog, SettingId.MotionBlur, cat, "Motion Blur",
                "Blur fast movement.", GameSettings.DefaultMotionBlur);

            AddToggle(catalog, SettingId.Subtitles, cat, "Subtitles",
                "Show subtitles for spoken dialogue.", GameSettings.DefaultSubtitles);

            AddDropdown(catalog, SettingId.SubtitleSize, cat, "Subtitle Size",
                "Text size for subtitles.",
                new List<string>(GameSettings.SubtitleSizeOptions), GameSettings.DefaultSubtitleSize);

            AddDropdown(catalog, SettingId.BloodAndGore, cat, "Blood & Gore",
                "Intensity of blood and dismemberment effects.",
                new List<string>(GameSettings.BloodAndGoreOptions), GameSettings.DefaultBloodAndGore);

            AddToggle(catalog, SettingId.StreamerMode, cat, "Streamer Mode",
                "Hide identifying information while streaming.", GameSettings.DefaultStreamerMode);
        }

        private static void AddGraphics(List<SettingItemData> catalog)
        {
            var cat = SettingCategory.Graphics;

            var qualityNames = QualitySettings.names;
            var qualityOptions = new List<string>(qualityNames.Length);
            for (var i = 0; i < qualityNames.Length; i++) qualityOptions.Add(qualityNames[i]);

            // A build with a single quality tier has nothing to choose, so the row is omitted rather than shown
            // offering one option.
            if (qualityOptions.Count > 1)
            {
                AddDropdown(catalog, SettingId.QualityLevel, cat, "Quality Preset",
                    "Overall visual quality. Lower presets trade detail for frame rate.",
                    qualityOptions, GameSettings.DefaultQualityLevel);
            }

            var resolutions = GameSettings.BuildResolutionOptions();
            if (resolutions.Count > 1)
            {
                var resolutionOptions = new List<string>(resolutions.Count);
                for (var i = 0; i < resolutions.Count; i++)
                    resolutionOptions.Add(resolutions[i].x + " x " + resolutions[i].y);

                AddDropdown(catalog, SettingId.Resolution, cat, "Resolution",
                    "Display resolution. Higher values need more GPU power.",
                    resolutionOptions, -1f);   // -1 marks "whatever the display already is"
            }

            AddSegmented(catalog, SettingId.FullscreenMode, cat, "Display Mode",
                "Exclusive fullscreen, or a resizable window.",
                new List<string> { "Fullscreen", "Windowed" }, GameSettings.DefaultFullscreenMode);

            AddToggle(catalog, SettingId.VSync, cat, "V-Sync",
                "Match the frame rate to the display to remove tearing.", GameSettings.DefaultVSync);

            var frameRateOptions = new List<string>();
            var frameRates = GameSettings.FrameRateOptions;
            for (var i = 0; i < frameRates.Length; i++)
                frameRateOptions.Add(frameRates[i] == 0 ? "Unlimited" : frameRates[i] + " fps");

            AddDropdown(catalog, SettingId.TargetFrameRate, cat, "Frame Rate Cap",
                "Upper limit on frame rate. V-Sync overrides this when enabled.",
                frameRateOptions, 0f);   // index 0 is "Unlimited"
        }

        private static void AddAudio(List<SettingItemData> catalog)
        {
            // Master only. The project ships no AudioMixer, so music and effects cannot be separated - offering
            // those rows would move nothing.
            AddSlider(catalog, SettingId.MasterVolume, SettingCategory.Audio, "Master Volume",
                "Overall game volume.", 0f, 1f, GameSettings.DefaultMasterVolume, "%", 100f);
        }

        private static void AddAccessibility(List<SettingItemData> catalog)
        {
            AddSlider(catalog, SettingId.TextScale, SettingCategory.Accessibility, "Text Size",
                "Scales every menu and HUD canvas for readability.",
                GameSettings.MinimumTextScale, GameSettings.MaximumTextScale,
                GameSettings.DefaultTextScale, "%", 100f, false);
        }
    }
}
