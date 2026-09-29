using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     Mirrors a <see cref="Slider" />'s value into a text label, e.g. "5 minutes", "90", "75%".
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. A bare slider shows a handle position and nothing else, so a player cannot tell whether
    ///     the field of view is 70 or 90. The catalogue stores each row's unit in
    ///     <see cref="SettingItemData.ValueSuffix" /> and <see cref="SettingItemData.ValueDisplayScale" />, and this
    ///     component is what turns those into text.
    ///     <para>
    ///         POLLS FOR THE SAME REASON <see cref="SettingsToggleVisual" /> DOES: rows are filled with
    ///         <c>SetValueWithoutNotify</c>, which raises no event, so a listener would never fire on load and the
    ///         label would show whatever the template was authored with.
    ///     </para>
    /// </remarks>
    [RequireComponent(typeof(Slider))]
    public sealed class SettingsSliderValueLabel : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI _valueLabel;

        [Tooltip("Appended verbatim, e.g. \" minutes\" or \"%\".")]
        [SerializeField] private string _suffix = string.Empty;

        [Tooltip("Multiplied into the raw slider value before display, e.g. 100 to show 0..1 as a percentage.")]
        [SerializeField] private float _displayScale = 1f;

        [Tooltip("Rounds the displayed number to a whole value.")]
        [SerializeField] private bool _roundToWhole = true;

        [Tooltip("Decimal places used when not rounding to a whole value.")]
        [SerializeField] private int _decimals = 1;

        private Slider _slider;
        private float _lastValue = float.NaN;

        private void Awake()
        {
            _slider = GetComponent<Slider>();
        }

        /// <summary>Applies the row's unit, so one shared template can serve every slider.</summary>
        public void Configure(string suffix, float displayScale, bool roundToWhole, int decimals)
        {
            _suffix = suffix ?? string.Empty;
            _displayScale = displayScale <= 0f ? 1f : displayScale;
            _roundToWhole = roundToWhole;
            _decimals = Mathf.Clamp(decimals, 0, 3);
            _lastValue = float.NaN;
            Refresh();
        }

        private void LateUpdate()
        {
            if (_slider == null) return;
            if (!float.IsNaN(_lastValue) && Mathf.Approximately(_slider.value, _lastValue)) return;

            _lastValue = _slider.value;
            Refresh();
        }

        private void Refresh()
        {
            if (_valueLabel == null || _slider == null) return;

            var shown = _slider.value * _displayScale;
            var text = _roundToWhole
                ? Mathf.RoundToInt(shown).ToString()
                : shown.ToString("F" + _decimals);

            _valueLabel.text = text + _suffix;
        }
    }
}
