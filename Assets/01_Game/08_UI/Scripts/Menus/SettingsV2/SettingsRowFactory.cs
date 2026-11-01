using System.Collections.Generic;
using UnityEngine;
using TMPro;

namespace Zombera.UI.SettingsV2
{
    public class SettingsRowFactory : MonoBehaviour
    {
        [Header("Containers")]
        [SerializeField] private RectTransform _contentRoot;

        [Header("Row Templates")]
        [SerializeField] private GameObject _sectionHeaderTemplate;
        [SerializeField] private GameObject _settingsRowTemplate;

        [Header("Control Templates")]
        [SerializeField] private GameObject _dropdownTemplate;
        [SerializeField] private GameObject _toggleTemplate;
        [SerializeField] private GameObject _sliderTemplate;
        [SerializeField] private GameObject _segmentedTemplate;

        public SettingsRowUI CreateRow(SettingItemData data, Transform parent)
        {
            if (_settingsRowTemplate == null) return null;

            GameObject rowObj = Instantiate(_settingsRowTemplate, parent);
            rowObj.SetActive(true);
            
            SettingsRowUI rowUI = rowObj.GetComponent<SettingsRowUI>();
            if (rowUI == null) rowUI = rowObj.AddComponent<SettingsRowUI>();
            
            rowUI.SetData(data);

            // A read-only row with no value text is a section header, not a binding: leave its value column empty
            // rather than instantiating a control around an empty string.
            if (data.Type == SettingType.ReadOnly && string.IsNullOrEmpty(data.ValueText))
            {
                if (rowUI.ControlContainer != null) rowUI.ControlContainer.gameObject.SetActive(false);
                return rowUI;
            }

            GameObject controlTemplate = GetControlTemplate(data.Type);
            if (controlTemplate != null && rowUI.ControlContainer != null)
            {
                GameObject controlObj = Instantiate(controlTemplate, rowUI.ControlContainer);
                controlObj.SetActive(true);

                // THE OPTIONS HAVE TO BE PUT INTO THE WIDGET. Instantiating the template produces an EMPTY
                // TMP_Dropdown - its option list is authored on the template as nothing, and TMP clamps every
                // assignment of .value into an empty list back to 0. So a dropdown row could be drawn, clicked and
                // read, and never change: measured, setting .value = 2 on the frame-rate row left it at 0 with
                // options=0. Populating here is what makes the control real.
                PopulateControl(controlObj, data);

                rowUI.Control = controlObj;
            }

            return rowUI;
        }

        /// <summary>
        ///     Fills an instantiated control with the row's option list and current display text.
        /// </summary>
        /// <remarks>
        ///     Kept in the factory rather than in <see cref="SettingsRowUI" /> because this is a creation step: the
        ///     row only ever reads or writes a control's value afterwards, and doing the population twice would
        ///     rebuild the dropdown menu on every refresh.
        /// </remarks>
        private static void PopulateControl(GameObject control, SettingItemData data)
        {
            if (control == null || data == null) return;

            if (data.Type == SettingType.ReadOnly)
            {
                // The segmented template's visible part is a cloned segment button. Building one option is what
                // makes the key visible; leaving the template alone would show only its inactive Segment child.
                var readOnlyControl = control.GetComponentInChildren<SettingsSegmentedControl>(true);
                if (readOnlyControl != null)
                {
                    readOnlyControl.Configure(new List<string> { data.ValueText }, 0);
                    return;
                }

                var readOnlyLabel = control.GetComponentInChildren<TextMeshProUGUI>(true);
                if (readOnlyLabel != null) readOnlyLabel.text = data.ValueText;
                return;
            }

            var dropdown = control.GetComponent<TMP_Dropdown>();
            if (dropdown != null)
            {
                dropdown.ClearOptions();

                var options = new List<TMP_Dropdown.OptionData>();
                if (data.Options != null)
                {
                    for (var i = 0; i < data.Options.Count; i++)
                        options.Add(new TMP_Dropdown.OptionData(data.Options[i]));
                }

                if (options.Count > 0) dropdown.AddOptions(options);
                dropdown.RefreshShownValue();
                return;
            }

            // THE RANGE BELONGS TO THE ROW, NOT THE TEMPLATE. Unity's Slider defaults to 0..1, so leaving it
            // unset clamped every slider to that span: the field-of-view row stored 1 instead of 90 and the
            // autosave row could never be moved past one minute. Rows are clamped again in GameSettings, but a
            // control that cannot represent its own setting is a control that silently rewrites it.
            var slider = control.GetComponent<UnityEngine.UI.Slider>();
            if (slider != null)
            {
                slider.minValue = data.MinValue;
                slider.maxValue = data.MaxValue;
            }

            // A slider shows its number through a companion label, and the unit belongs to the row rather than the
            // template - so the row's suffix/scale is pushed in here, at creation, where the data is still in hand.
            var sliderLabel = control.GetComponentInChildren<SettingsSliderValueLabel>(true);
            if (sliderLabel != null)
            {
                sliderLabel.Configure(data.ValueSuffix, data.ValueDisplayScale, data.WholeNumbers, 1);
                return;
            }

            // Segments are cloned per option, so this is the only point at which the row's option list is known.
            var segmented = control.GetComponentInChildren<SettingsSegmentedControl>(true);
            if (segmented != null)
            {
                segmented.Configure(data.Options, Mathf.RoundToInt(data.DefaultValue));
                return;
            }

            // The segmented template is a value label with no buttons to press, so the best it can do is show the
            // option that is currently in effect. Turning it into a real chooser means authoring buttons into that
            // template; until then it is honest about being read-only rather than silently clickable and inert.
            var label = control.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null && data.Options != null && data.Options.Count > 0)
                label.text = data.Options[0];
        }

        public void CreateSectionHeader(string title, Transform parent)
        {
            if (_sectionHeaderTemplate == null) return;

            GameObject headerObj = Instantiate(_sectionHeaderTemplate, parent);
            headerObj.SetActive(true);
            
            TextMeshProUGUI label = headerObj.GetComponent<TextMeshProUGUI>();
            if (label != null) label.text = title;
        }

        private GameObject GetControlTemplate(SettingType type)
        {
            return type switch
            {
                SettingType.Dropdown => _dropdownTemplate,
                SettingType.Toggle => _toggleTemplate,
                SettingType.Slider => _sliderTemplate,
                SettingType.Segmented => _segmentedTemplate,
                SettingType.ReadOnly => _segmentedTemplate,
                _ => null
            };
        }
    }
}
