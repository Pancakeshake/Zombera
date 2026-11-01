using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.SettingsV2
{
    /// <summary>
    ///     A row of mutually exclusive buttons - the segmented chooser used for two-or-three way settings.
    /// </summary>
    /// <remarks>
    ///     WHY SEGMENTS ARE BUILT AT RUNTIME. The option list is the row's, not the template's: one template has to
    ///     serve a two-way choice like Fullscreen/Windowed and a three-way one like Off/Reduced/Full. Authoring a
    ///     fixed pair of buttons would have meant either a second template per option count or an empty slot on
    ///     every two-option row. Cloning one authored segment per option is the version that stays correct as rows
    ///     are added.
    ///     <para>
    ///         IT EXPOSES AN EVENT RATHER THAN BEING POLLED. Unlike the toggle and slider visuals, nothing writes a
    ///         segmented value except a click, so there is no "populated without notify" path to miss - and the
    ///         controller already needs to mark itself dirty on the click.
    ///     </para>
    /// </remarks>
    public sealed class SettingsSegmentedControl : MonoBehaviour
    {
        [Header("Parts")]
        [SerializeField] private RectTransform _container;
        [SerializeField] private Button _segmentTemplate;

        [Header("Selected")]
        [SerializeField] private Color _selectedFill = new Color(0.839f, 0.655f, 0.318f, 1f);
        [SerializeField] private Color _selectedText = new Color(0.039f, 0.063f, 0.094f, 1f);

        [Header("Unselected")]
        [SerializeField] private Color _normalFill = new Color(0.067f, 0.071f, 0.082f, 1f);
        [SerializeField] private Color _normalText = new Color(0.824f, 0.847f, 0.855f, 1f);

        private readonly List<Button> _segments = new List<Button>(4);

        /// <summary>Raised when the player picks a different segment. Not raised by <see cref="SetValueWithoutNotify" />.</summary>
        public event Action<int> ValueChanged;

        /// <summary>Index of the selected option, or 0 when nothing is configured.</summary>
        public int Value { get; private set; }

        /// <summary>Rebuilds the segment buttons for a row's option list.</summary>
        public void Configure(IList<string> options, int selected)
        {
            Clear();

            if (_container == null || _segmentTemplate == null || options == null) return;

            for (var i = 0; i < options.Count; i++)
            {
                var index = i;
                var segment = Instantiate(_segmentTemplate, _container);
                segment.gameObject.SetActive(true);
                segment.name = "Segment" + i;

                var label = segment.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null) label.text = options[i];

                segment.onClick.AddListener(() => Select(index));
                _segments.Add(segment);
            }

            _segmentTemplate.gameObject.SetActive(false);
            SetValueWithoutNotify(selected);
        }

        /// <summary>
        ///     Shows one read-only value: a read-only value is not a choice, so it uses the neutral colours and
        ///     takes no click, hover or tint.
        /// </summary>
        public void ConfigureReadOnly(string text)
        {
            Configure(new List<string> { text }, 0);
            if (_segments.Count != 1) return;

            var segment = _segments[0];

            var image = segment.GetComponent<Image>();
            if (image != null) image.color = _normalFill;

            var label = segment.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null) label.color = _normalText;

            segment.enabled = false;
        }

        /// <summary>Applies a stored value without reporting it as a player edit.</summary>
        public void SetValueWithoutNotify(int index)
        {
            Value = _segments.Count == 0 ? 0 : Mathf.Clamp(index, 0, _segments.Count - 1);
            Refresh();
        }

        private void Select(int index)
        {
            if (index == Value) return;

            SetValueWithoutNotify(index);
            ValueChanged?.Invoke(Value);
        }

        private void Refresh()
        {
            for (var i = 0; i < _segments.Count; i++)
            {
                var isOn = i == Value;

                var image = _segments[i].GetComponent<Image>();
                if (image != null) image.color = isOn ? _selectedFill : _normalFill;

                var label = _segments[i].GetComponentInChildren<TextMeshProUGUI>(true);
                if (label != null) label.color = isOn ? _selectedText : _normalText;
            }
        }

        private void Clear()
        {
            for (var i = 0; i < _segments.Count; i++)
                if (_segments[i] != null) Destroy(_segments[i].gameObject);

            _segments.Clear();
        }
    }
}
