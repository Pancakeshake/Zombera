using UnityEngine;

namespace Zombera.UI.Menus.CharacterCreation
{
    /// <summary>
    ///     Restores one character-creator slider to its default value.
    /// </summary>
    /// <remarks>
    ///     A TRIGGER, NOT A VALUE CHANGE. The customization controller calls <c>RemoveAllListeners()</c> on every
    ///     body slider when it binds, so a reset button cannot usefully call a controller method - it would have to
    ///     know which DNA attribute the row drives. Writing <c>slider.value</c> instead makes the controller's own
    ///     <c>onValueChanged</c> listener fire, so the reset travels the exact same path as a drag, including the
    ///     UMA DNA write and the value readout refresh.
    ///     <para>
    ///         The reset is written even when the value already matches, because
    ///         <c>Slider.value</c> short-circuits assignment of an equal value and the readout would be left
    ///         stale if the caller had drifted it some other way.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("")]
    public sealed class CharacterCreatorSliderReset : MonoBehaviour
    {
        [SerializeField] private UnityEngine.UI.Slider _slider;

        [SerializeField] private float _defaultValue = 0.5f;

        /// <summary>Set by the layout builder; also usable from the inspector.</summary>
        public void Configure(UnityEngine.UI.Slider slider, float defaultValue)
        {
            _slider = slider;
            _defaultValue = defaultValue;
        }

        public void ResetToDefault()
        {
            if (_slider == null) return;

            var target = Mathf.Clamp(_defaultValue, _slider.minValue, _slider.maxValue);
            if (Mathf.Approximately(_slider.value, target))
            {
                // Assignment of an equal value is a no-op on the Slider, so nudge it to force the change through.
                _slider.value = target >= _slider.maxValue ? _slider.minValue : target + Mathf.Epsilon;
            }

            _slider.value = target;
        }
    }
}
