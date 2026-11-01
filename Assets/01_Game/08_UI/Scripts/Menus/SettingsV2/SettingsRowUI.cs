using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.UI.SettingsV2
{
    public class SettingsRowUI : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI _label;
        [SerializeField] private RectTransform _controlContainer;

        public TextMeshProUGUI Label => _label;
        public RectTransform ControlContainer => _controlContainer;

        /// <summary>The instantiated control for this row, or null when its template was missing.</summary>
        public GameObject Control { get; set; }

        public SettingItemData Data { get; set; }

        public void SetData(SettingItemData data)
        {
            Data = data;
            if (_label != null) _label.text = data.Title;
        }

        /// <summary>
        ///     Writes a stored value into this row's control without firing its change callback.
        /// </summary>
        /// <remarks>
        ///     THE "WITHOUT NOTIFY" PART IS LOAD-BEARING. Populating rows happens while the page is opening, and a
        ///     notifying set would mark every setting as changed the instant the page appeared - so the Apply button
        ///     would light up on its own and the unsaved-changes prompt would fire on a page the player had not
        ///     touched.
        /// </remarks>
        public void SetValueWithoutNotify(float value)
        {
            if (Control == null) return;

            var toggle = Control.GetComponent<Toggle>();
            if (toggle != null)
            {
                toggle.SetIsOnWithoutNotify(value >= 0.5f);
                return;
            }

            var slider = Control.GetComponentInChildren<Slider>(true);
            if (slider != null)
            {
                slider.SetValueWithoutNotify(value);
                return;
            }

            var dropdown = Control.GetComponentInChildren<TMP_Dropdown>(true);
            if (dropdown != null)
            {
                dropdown.SetValueWithoutNotify(Mathf.RoundToInt(value));
                return;
            }

            var segmented = Control.GetComponentInChildren<SettingsSegmentedControl>(true);
            if (segmented != null) segmented.SetValueWithoutNotify(Mathf.RoundToInt(value));
        }

        /// <summary>Reads the control's current value back out, for committing on Apply.</summary>
        public bool TryReadValue(out float value)
        {
            value = 0f;
            if (Data != null && Data.Type == SettingType.ReadOnly) return false;
            if (Control == null) return false;

            var toggle = Control.GetComponent<Toggle>();
            if (toggle != null)
            {
                value = toggle.isOn ? 1f : 0f;
                return true;
            }

            var slider = Control.GetComponentInChildren<Slider>(true);
            if (slider != null)
            {
                value = slider.value;
                return true;
            }

            var dropdown = Control.GetComponentInChildren<TMP_Dropdown>(true);
            if (dropdown != null)
            {
                value = dropdown.value;
                return true;
            }

            var segmented = Control.GetComponentInChildren<SettingsSegmentedControl>(true);
            if (segmented != null)
            {
                value = segmented.Value;
                return true;
            }

            return false;
        }
    }
}
