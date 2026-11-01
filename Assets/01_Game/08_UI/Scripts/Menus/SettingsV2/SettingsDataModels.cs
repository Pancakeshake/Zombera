using System;
using System.Collections.Generic;

namespace Zombera.UI.SettingsV2
{
    public enum SettingCategory
    {
        General,
        Graphics,
        Audio,
        Controls,
        Gameplay,
        Accessibility
    }

    public enum SettingType
    {
        Dropdown,
        Toggle,
        Slider,
        Segmented,

        /// <summary>A label-only row. It displays a live value and is never read by Apply or Reset.</summary>
        ReadOnly
    }

    /// <summary>
    ///     Identifies a setting the game can actually change.
    /// </summary>
    /// <remarks>
    ///     AN ENUM, NOT A STRING KEY. A string would let a row be named with a typo and fail only at runtime, in
    ///     whichever scene happened to open the settings page. An enum makes every unhandled case a compile error,
    ///     and the switch that applies the values cannot silently end up with a branch nobody wrote.
    ///     <para>
    ///         Only settings this project can genuinely wire are listed. Controls is represented by one id because
    ///         its rows are READ-ONLY and carry no stored value - the real binding data comes from the shared
    ///         gameplay action map. There is no per-bus audio entry because the project ships no AudioMixer - a row
    ///         that moves nothing is worse than a row that is absent.
    ///     </para>
    /// </remarks>
    public enum SettingId
    {
        QualityLevel = 0,
        Resolution = 1,
        FullscreenMode = 2,
        VSync = 3,
        TargetFrameRate = 4,
        MasterVolume = 5,
        TextScale = 6,

        // General - the set the reference art shows on its default tab.
        Language = 20,
        DisplayHints = 21,
        ShowTutorials = 22,
        Autosave = 23,
        AutosaveInterval = 24,
        FieldOfView = 25,
        ScreenShake = 26,
        MotionBlur = 27,
        Subtitles = 28,
        SubtitleSize = 29,
        BloodAndGore = 30,
        StreamerMode = 31,

        // Controls - read-only rows. One id is enough because Apply never writes them.
        Controls = 40
    }

    [Serializable]
    public class SettingItemData
    {
        /// <summary>Which real setting this row edits. Drives both display and persistence.</summary>
        public SettingId Key;

        public string Title;
        public string Description;
        public SettingCategory Category;
        public SettingType Type;
        public List<string> Options;
        public float MinValue;
        public float MaxValue;

        /// <summary>
        ///     The value this setting returns to on Reset. Read from the same source that supplies the shipped
        ///     default, so "reset" and "first launch" can never disagree.
        /// </summary>
        public float DefaultValue;

        /// <summary>
        ///     Unit shown after a slider's number, e.g. " minutes" or "%". Empty for a bare number.
        /// </summary>
        /// <remarks>
        ///     Carried on the row rather than authored per template so one slider template can serve every unit -
        ///     otherwise each new slider row would mean another template to keep in sync.
        /// </remarks>
        public string ValueSuffix = string.Empty;

        /// <summary>
        ///     Multiplied into the raw slider value for display, so a 0..1 stored value can read as a percentage.
        /// </summary>
        public float ValueDisplayScale = 1f;

        /// <summary>
        ///     True when the displayed number should be rounded to a whole value.
        /// </summary>
        /// <remarks>
        ///     DISPLAY ONLY - the slider itself never snaps. Screen shake stores 0..1 and displays "75%", so snapping
        ///     the control would leave the player a choice of 0% or 100%.
        /// </remarks>
        public bool WholeNumbers = true;

        /// <summary>
        ///     For a <see cref="SettingType.ReadOnly" /> Controls row, the action this line describes. Lets the
        ///     catalogue be checked one-for-one against the shared action map.
        /// </summary>
        public string ActionName;

        /// <summary>
        ///     For a <see cref="SettingType.ReadOnly" /> row, the live value to display (a binding string, never a
        ///     typed-up key list).
        /// </summary>
        public string ValueText;
    }
}
