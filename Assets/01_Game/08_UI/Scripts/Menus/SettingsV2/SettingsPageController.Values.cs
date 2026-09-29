using UnityEngine;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     Translates between a row's widget value and the stored <see cref="GameSettings" /> field it edits.
    /// </summary>
    /// <remarks>
    ///     SPLIT OUT OF THE CONTROLLER, AND SPLIT AGAIN BY CATEGORY. Most rows are a straight pass-through, but a few
    ///     are not - a resolution row stores pixels while its dropdown stores an option index, and the frame-rate row
    ///     stores a rate while its dropdown stores a position in <c>FrameRateOptions</c>. Keeping those translations
    ///     next to the plain ones in a single switch made one method that had to be read in full to change any row;
    ///     grouped by category, a new row touches one short method and nothing else.
    /// </remarks>
    public partial class SettingsPageController
    {
        /// <summary>
        ///     Current stored value for a row, expressed in that row's own units - i.e. whatever its widget expects.
        /// </summary>
        private float ReadStoredValue(SettingItemData item)
        {
            switch (item.Category)
            {
                case SettingCategory.General: return ReadGeneral(item.Key, item.DefaultValue);
                case SettingCategory.Graphics: return ReadGraphics(item.Key, item.DefaultValue);
                case SettingCategory.Audio: return _settings.MasterVolume;
                case SettingCategory.Accessibility: return _settings.TextScale;
                default: return item.DefaultValue;
            }
        }

        private float ReadGeneral(SettingId key, float fallback)
        {
            switch (key)
            {
                case SettingId.Language: return _settings.Language;
                case SettingId.DisplayHints: return _settings.DisplayHints;
                case SettingId.ShowTutorials: return _settings.ShowTutorials;
                case SettingId.Autosave: return _settings.Autosave;
                case SettingId.AutosaveInterval: return _settings.AutosaveInterval;
                case SettingId.FieldOfView: return _settings.FieldOfView;
                case SettingId.ScreenShake: return _settings.ScreenShake;
                case SettingId.MotionBlur: return _settings.MotionBlur;
                case SettingId.Subtitles: return _settings.Subtitles;
                case SettingId.SubtitleSize: return _settings.SubtitleSize;
                case SettingId.BloodAndGore: return _settings.BloodAndGore;
                case SettingId.StreamerMode: return _settings.StreamerMode;
                default: return fallback;
            }
        }

        private float ReadGraphics(SettingId key, float fallback)
        {
            switch (key)
            {
                case SettingId.QualityLevel: return _settings.QualityLevel;
                case SettingId.FullscreenMode: return _settings.FullscreenMode;
                case SettingId.VSync: return _settings.VSync;
                case SettingId.Resolution: return ReadResolutionIndex();
                case SettingId.TargetFrameRate: return ReadFrameRateIndex();
                default: return fallback;
            }
        }

        /// <summary>
        ///     Option index of the resolution actually in effect, for the resolutions dropdown.
        /// </summary>
        /// <remarks>
        ///     With no stored choice the display's own mode is selected rather than option 0, so a first launch shows
        ///     the mode the player is already running instead of silently offering to change it.
        /// </remarks>
        private float ReadResolutionIndex()
        {
            if (!_settings.HasResolutionChoice) return ResolveCurrentResolutionIndex();

            var index = _resolutionChoices.IndexOf(
                new Vector2Int(_settings.ResolutionWidth, _settings.ResolutionHeight));
            return index >= 0 ? index : ResolveCurrentResolutionIndex();
        }

        private float ReadFrameRateIndex()
        {
            var index = System.Array.IndexOf(GameSettings.FrameRateOptions, _settings.TargetFrameRate);
            return index >= 0 ? index : 0;
        }

        /// <summary>Copies a row's widget value back into the store, in the store's own units.</summary>
        private void WriteStoredValue(SettingItemData item, float value)
        {
            switch (item.Category)
            {
                case SettingCategory.General: WriteGeneral(item.Key, value); break;
                case SettingCategory.Graphics: WriteGraphics(item.Key, value); break;
                case SettingCategory.Audio: _settings.MasterVolume = value; break;
                case SettingCategory.Accessibility: _settings.TextScale = value; break;
            }
        }

        private void WriteGeneral(SettingId key, float value)
        {
            switch (key)
            {
                case SettingId.Language: _settings.Language = Mathf.RoundToInt(value); break;
                case SettingId.DisplayHints: _settings.DisplayHints = ToFlag(value); break;
                case SettingId.ShowTutorials: _settings.ShowTutorials = ToFlag(value); break;
                case SettingId.Autosave: _settings.Autosave = ToFlag(value); break;
                case SettingId.AutosaveInterval: _settings.AutosaveInterval = value; break;
                case SettingId.FieldOfView: _settings.FieldOfView = value; break;
                case SettingId.ScreenShake: _settings.ScreenShake = value; break;
                case SettingId.MotionBlur: _settings.MotionBlur = ToFlag(value); break;
                case SettingId.Subtitles: _settings.Subtitles = ToFlag(value); break;
                case SettingId.SubtitleSize: _settings.SubtitleSize = Mathf.RoundToInt(value); break;
                case SettingId.BloodAndGore: _settings.BloodAndGore = Mathf.RoundToInt(value); break;
                case SettingId.StreamerMode: _settings.StreamerMode = ToFlag(value); break;
            }
        }

        private void WriteGraphics(SettingId key, float value)
        {
            switch (key)
            {
                case SettingId.QualityLevel:
                    _settings.QualityLevel = Mathf.RoundToInt(value);
                    break;

                case SettingId.FullscreenMode:
                    _settings.FullscreenMode = Mathf.RoundToInt(value);
                    break;

                case SettingId.VSync:
                    _settings.VSync = ToFlag(value);
                    break;

                case SettingId.Resolution:
                {
                    var index = Mathf.RoundToInt(value);
                    if (index < 0 || index >= _resolutionChoices.Count) break;
                    var choice = _resolutionChoices[index];
                    _settings.ResolutionWidth = choice.x;
                    _settings.ResolutionHeight = choice.y;
                    break;
                }

                case SettingId.TargetFrameRate:
                {
                    var index = Mathf.Clamp(Mathf.RoundToInt(value), 0, GameSettings.FrameRateOptions.Length - 1);
                    _settings.TargetFrameRate = GameSettings.FrameRateOptions[index];
                    break;
                }
            }
        }

        /// <summary>A toggle row reads back as 0 or 1, never as a fractional on.</summary>
        private static int ToFlag(float value) => value >= 0.5f ? 1 : 0;
    }
}
