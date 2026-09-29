using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     Presents one category tab in the settings rail: background, accent strip, icon and label.
    /// </summary>
    /// <remarks>
    ///     WHY IT COMPARES STATE INSTEAD OF LISTENING TO THE TOGGLE. The page selects its opening tab with
    ///     <c>Toggle.SetIsOnWithoutNotify</c>, precisely so that populating the page does not look like a player
    ///     edit. That call raises no event, so a listener-only implementation left the opening tab drawn as if it
    ///     were unselected - and left it that way after a Reset too. One bool comparison per frame is cheaper than
    ///     reaching into every write path.
    /// </remarks>
    [RequireComponent(typeof(Toggle))]
    public sealed class SettingsNavigationButton : MonoBehaviour
    {
        [Header("Parts")]
        [SerializeField] private GameObject _selectionRoot;
        [SerializeField] private TextMeshProUGUI _label;
        [SerializeField] private Image _icon;
        [SerializeField] private Image _backgroundImage;

        [Header("Selected")]
        [SerializeField] private Color _selectedLabel = new Color(0.878f, 0.706f, 0.361f, 1f);
        [SerializeField] private Color _selectedIcon = new Color(0.878f, 0.706f, 0.361f, 1f);
        [SerializeField] private Color _selectedBackground = new Color(0.078f, 0.067f, 0.047f, 1f);

        [Header("Unselected")]
        [SerializeField] private Color _normalLabel = new Color(0.678f, 0.671f, 0.663f, 1f);
        [SerializeField] private Color _normalIcon = new Color(0.451f, 0.443f, 0.435f, 1f);
        [SerializeField] private Color _normalBackground = new Color(0.024f, 0.027f, 0.035f, 1f);

        private Toggle _toggle;
        private bool _lastState;
        private bool _hasState;

        private void Awake()
        {
            _toggle = GetComponent<Toggle>();
        }

        private void LateUpdate()
        {
            if (_toggle == null) return;
            if (_hasState && _toggle.isOn == _lastState) return;

            _lastState = _toggle.isOn;
            _hasState = true;
            UpdateVisuals(_toggle.isOn);
        }

        private void UpdateVisuals(bool isOn)
        {
            if (_selectionRoot != null) _selectionRoot.SetActive(isOn);
            if (_label != null) _label.color = isOn ? _selectedLabel : _normalLabel;
            if (_icon != null) _icon.color = isOn ? _selectedIcon : _normalIcon;
            if (_backgroundImage != null) _backgroundImage.color = isOn ? _selectedBackground : _normalBackground;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (_toggle == null) _toggle = GetComponent<Toggle>();
            if (_toggle != null) UpdateVisuals(_toggle.isOn);
        }
#endif
    }
}
