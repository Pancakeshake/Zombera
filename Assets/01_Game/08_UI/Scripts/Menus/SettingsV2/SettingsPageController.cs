using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Zombera.UI.SettingsV2
{
    public partial class SettingsPageController : MonoBehaviour
    {
        public event Action OnHide;

        [Header("Panels")]
        [SerializeField] private RectTransform _leftPanel;
        [SerializeField] private RectTransform _centerPanel;
        [SerializeField] private RectTransform _rightPanel;
        [SerializeField] private RectTransform _contentRoot;

        [Header("Info Panel")]
        [SerializeField] private TextMeshProUGUI _infoTitle;
        [SerializeField] private TextMeshProUGUI _infoDescription;

        [Header("Controls")]
        [SerializeField] private Button _applyButton;
        [SerializeField] private Button _backButton;
        [SerializeField] private Button _closeButton;

        [Tooltip("Restores every setting to its shipped default. Optional; the page works without it.")]
        [SerializeField] private Button _resetButton;

        [Header("Factory")]
        [SerializeField] private SettingsRowFactory _rowFactory;

        private List<SettingItemData> _settingsData = new List<SettingItemData>();

        /// <summary>Rows currently built, so their values can be read back on Apply.</summary>
        private readonly List<SettingsRowUI> _activeRows = new List<SettingsRowUI>();

        /// <summary>
        ///     The player's real settings. Held here so the page edits one object and commits it on Apply, rather
        ///     than writing each change straight through - which is what makes Back-without-Apply meaningful.
        /// </summary>
        private GameSettings _settings;

        /// <summary>Resolution choices for this machine, parallel to the Resolution row's option list.</summary>
        private readonly List<Vector2Int> _resolutionChoices = new List<Vector2Int>();

        private bool _hasPendingChanges = false;
        private SettingCategory _currentCategory = SettingCategory.General;
        private bool _awaitingConfirmation = false;

        public bool IsVisible => gameObject.activeSelf;
        public void Show() 
        {
            gameObject.SetActive(true);
            OpenSettings();
        }
        public void Hide() => CloseSettings();

        private void Awake()
        {
            CacheAnimationRestState();

            _settings = GameSettings.Load();
            _resolutionChoices.AddRange(GameSettings.BuildResolutionOptions());
            _settingsData = BuildSettingsCatalog();

            if (_applyButton != null)
            {
                _applyButton.onClick.AddListener(ApplySettings);
                _applyButton.interactable = false;
            }

            if (_backButton != null) _backButton.onClick.AddListener(() => TryCloseOrBack("Back"));
            if (_closeButton != null) _closeButton.onClick.AddListener(() => TryCloseOrBack("Close"));

            if (_resetButton != null)
            {
                _resetButton.onClick.AddListener(ResetToDefaults);
                _resetButton.interactable = true;
            }

            WireNavigationButtons();
            }

        private void Start()
        {
            // Initial selection
            SelectNavButton(SettingCategory.General);
            SwitchCategory(SettingCategory.General);
        }

        private void Update()
        {
            HandleResponsiveUI();
        }

        private void HandleResponsiveUI()
        {
            if (_rightPanel != null)
            {
                bool isWide = Screen.width >= 1024;
                if (_rightPanel.gameObject.activeSelf != isWide)
                {
                    _rightPanel.gameObject.SetActive(isWide);
                }
            }
        }

        private void WireNavigationButtons()
        {
            if (_leftPanel == null) return;

            var navButtons = _leftPanel.GetComponentsInChildren<SettingsNavigationButton>(true);
            foreach (var btn in navButtons)
            {
                var toggle = btn.GetComponent<Toggle>();
                if (toggle != null)
                {
                    string btnName = btn.gameObject.name.Replace("_Button", "");
                    if (System.Enum.TryParse(btnName, true, out SettingCategory category))
                    {
                        toggle.onValueChanged.AddListener((isOn) => {
                            if (isOn) SwitchCategory(category);
                        });
                    }
                }
            }
        }

        private void SelectNavButton(SettingCategory category)
        {
            if (_leftPanel == null) return;
            var navButtons = _leftPanel.GetComponentsInChildren<SettingsNavigationButton>(true);
            foreach (var btn in navButtons)
            {
                string btnName = btn.gameObject.name.Replace("_Button", "");
                if (System.Enum.TryParse(btnName, true, out SettingCategory cat) && cat == category)
                {
                    var toggle = btn.GetComponent<Toggle>();
                    if (toggle != null) toggle.SetIsOnWithoutNotify(true);
                }
            }
        }

        public void SwitchCategory(SettingCategory category)
        {
            _currentCategory = category;

            // Clear existing rows
            if (_contentRoot != null)
            {
                foreach (Transform child in _contentRoot)
                {
                    // Hide before destroying: Destroy is deferred to the end of the frame, so an active stale row
                    // would still be laid out alongside the new ones and the list would briefly show every entry
                    // twice, at double height, before snapping back.
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
            }

            _activeRows.Clear();

            // Update Info Panel
            if (_infoTitle != null) _infoTitle.text = category.ToString().ToUpper();
            if (_infoDescription != null) 
            {
                _infoDescription.text = GetCategoryDescription(category);
            }

            // Create new rows
            var items = _settingsData.Where(x => x.Category == category).ToList();
            if (_rowFactory == null) return;

            // No section header in the list: the page already draws the category name and its description above
            // the rows, so a header here printed the same word twice and pushed the first row down onto it.
            foreach (var item in items)
            {
                var rowUI = _rowFactory.CreateRow(item, _contentRoot);
                if (rowUI == null) continue;

                // Read-only rows display a live value already written by the factory; they have no stored value,
                // so they must not enter the Apply/Reset path.
                if (item.Type == SettingType.ReadOnly) continue;
                if (rowUI.Control == null) continue;

                // Show the value that is actually in effect, not the template's authored default.
                rowUI.SetValueWithoutNotify(ReadStoredValue(item));
                SubscribeToChanges(rowUI.Control);
                _activeRows.Add(rowUI);
            }
        }

        /// <summary>
        ///     Option index of the resolution currently being displayed.
        /// </summary>
        private int ResolveCurrentResolutionIndex()
        {
            var index = _resolutionChoices.IndexOf(new Vector2Int(Screen.width, Screen.height));
            return index >= 0 ? index : 0;
        }

        private string GetCategoryDescription(SettingCategory category)
        {
            return category switch
            {
                SettingCategory.General => "Basic game settings and preferences.",
                SettingCategory.Graphics => "Visual quality and performance settings.",
                SettingCategory.Audio => "Volume levels for music, effects, and master output.",
                SettingCategory.Controls => "Read-only list of the keys the game uses, including how to talk to people.",
                SettingCategory.Gameplay => "Settings related to game difficulty and mechanics.",
                SettingCategory.Accessibility => "Options to improve game accessibility and readability.",
                _ => "Adjust settings for this category."
            };
        }

        private void SubscribeToChanges(GameObject control)
        {
            var toggle = control.GetComponent<Toggle>();
            if (toggle != null) toggle.onValueChanged.AddListener(_ => SetDirty());

            var slider = control.GetComponentInChildren<Slider>();
            if (slider != null) slider.onValueChanged.AddListener(_ => SetDirty());

            var dropdown = control.GetComponent<TMP_Dropdown>();
            if (dropdown != null) dropdown.onValueChanged.AddListener(_ => SetDirty());

            var segmented = control.GetComponentInChildren<SettingsSegmentedControl>(true);
            if (segmented != null) segmented.ValueChanged += _ => SetDirty();
        }

        private void SetDirty()
        {
            if (!_hasPendingChanges)
            {
                _hasPendingChanges = true;
                if (_applyButton != null) _applyButton.interactable = true;
                _awaitingConfirmation = false;
            }
        }

        public void ApplySettings()
        {
            // Read every built row back into the store. Only the visible category has rows, so this commits the
            // edits the player can actually see; the rest keep whatever they already held.
            for (var i = 0; i < _activeRows.Count; i++)
            {
                var row = _activeRows[i];
                if (row?.Data == null) continue;
                if (!row.TryReadValue(out var value)) continue;

                WriteStoredValue(row.Data, value);
            }

            _settings.Clamp();
            _settings.Apply();
            _settings.Save();

            _hasPendingChanges = false;
            _awaitingConfirmation = false;
            if (_applyButton != null) _applyButton.interactable = false;

            Debug.Log("[SettingsPageController] Applied and saved settings to '" + GameSettings.FilePath + "'.");
        }

        /// <summary>
        ///     Returns every setting to its shipped default, then re-shows the current category.
        /// </summary>
        /// <remarks>
        ///     Reset writes the defaults into the store and refreshes the rows, but deliberately does NOT save or
        ///     apply - that stays the Apply button's job. Applying immediately would make Reset a hidden commit, so a
        ///     player who reset by accident and pressed Back would find their old values already gone.
        /// </remarks>
        public void ResetToDefaults()
        {
            _settings.ResetToDefaults();

            // Rows are rebuilt rather than patched so every control reflects the default, including the ones whose
            // widget type has no single value to set.
            SwitchCategory(_currentCategory);

            SetDirty();
            Debug.Log("[SettingsPageController] Reset to defaults (not yet applied).");
        }

        private void TryCloseOrBack(string action)
        {
            if (_hasPendingChanges && !_awaitingConfirmation)
            {
                Debug.LogWarning($"Unsaved changes! Click '{action}' again to confirm and discard changes.");
                _awaitingConfirmation = true;
                return;
            }

            CloseSettings();
        }


    }
}
