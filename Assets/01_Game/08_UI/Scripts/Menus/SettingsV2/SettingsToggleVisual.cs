using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     Plays a switch through a strip of painted frames, forwards when it turns on and backwards when it turns off.
    /// </summary>
    /// <remarks>
    ///     WHY A FRAME STRIP RATHER THAN A SLIDING KNOB. The transition is not just a knob changing position: the
    ///     track lights up progressively and the knob's own shading shifts from dark metal to gold. That is a
    ///     lighting change across the whole control, which compositing separate track and knob sprites reproduces
    ///     badly and a painted sequence reproduces exactly.
    ///     <para>
    ///         WHY IT IS NOT AN ANIMATOR. The strip is linear and one-shot in each direction, so an Animator
    ///         Controller, a state machine and a clip would be several assets to express what is one float moving
    ///         between two values. This also keeps the direction correct: an AnimationClip would need a second clip
    ///         to play in reverse.
    ///     </para>
    ///     <para>
    ///         WHY IT POLLS INSTEAD OF LISTENING. Rows are populated through <c>Toggle.SetIsOnWithoutNotify</c>,
    ///         which deliberately does NOT raise <c>onValueChanged</c> - that is what stops the Apply button lighting
    ///         up on its own the moment the page opens. A listener-based version would sit on whichever frame it was
    ///         authored with, on every load.
    ///     </para>
    /// </remarks>
    [RequireComponent(typeof(Toggle))]
    public sealed class SettingsToggleVisual : MonoBehaviour
    {
        [Header("State frames (off -> on)")]
        [SerializeField] private Image _image;
        [SerializeField] private Sprite[] _frames;

        [Tooltip("Seconds to travel the full strip. UI state changes want to be short; past ~0.3s it reads as lag.")]
        [SerializeField] private float _duration = 0.18f;

        [SerializeField] private Color _enabledTint = Color.white;
        [SerializeField] private Color _disabledTint = new Color(1f, 1f, 1f, 0.45f);

        /// <summary>Fractional position along the strip, so playback is frame-rate independent.</summary>
        private float _current;

        private Toggle _toggle;
        private bool _hasState;

        private void Awake()
        {
            _toggle = GetComponent<Toggle>();
            if (_image == null) _image = GetComponent<Image>();
        }

        private void LateUpdate()
        {
            if (_toggle == null || _frames == null || _frames.Length == 0) return;

            var target = _toggle.isOn ? _frames.Length - 1 : 0;

            // First pass snaps rather than animates: the page opens with values already set, and playing every
            // switch from off to its stored state would flicker the whole tab on open.
            if (!_hasState)
            {
                _hasState = true;
                _current = target;
                ApplyFrame();
                return;
            }

            if (Mathf.Approximately(_current, target)) return;

            var step = (_frames.Length - 1) / Mathf.Max(0.01f, _duration) * Time.unscaledDeltaTime;
            _current = Mathf.MoveTowards(_current, target, step);
            ApplyFrame();
        }

        private void ApplyFrame()
        {
            if (_image == null) return;

            var i = Mathf.Clamp(Mathf.RoundToInt(_current), 0, _frames.Length - 1);
            if (_frames[i] != null) _image.sprite = _frames[i];
            _image.color = _toggle != null && !_toggle.interactable ? _disabledTint : _enabledTint;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (_image == null) _image = GetComponent<Image>();
            if (_image != null && _frames != null && _frames.Length > 0 && _frames[0] != null)
                _image.sprite = _frames[0];
        }
#endif
    }
}
