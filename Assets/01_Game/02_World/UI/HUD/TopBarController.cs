#region

using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Zombera.Characters.DirectControl;
using Zombera.Core;
using Zombera.Environment;

#endregion

namespace Zombera.UI
{
    [AddComponentMenu("Zombera/UI/Top Bar Controller")]
    [DisallowMultipleComponent]
    public sealed class TopBarController : MonoBehaviour
    {
        // ── Serialized ────────────────────────────────────────────────────────

        [Header("Time Display")] [SerializeField]
        private TextMeshProUGUI dayTimeText;

        [Header("Time Buttons")] [SerializeField]
        private Button pauseButton;

        [SerializeField] private Button speed1XButton;
        [SerializeField] private Button speed2XButton;
        [SerializeField] private Button speed4XButton;

        [Header("Tab Buttons")] [SerializeField]
        private Button squadTabButton;

        [SerializeField] private Button inventoryTabButton;
        [SerializeField] private Button craftingTabButton;
        [SerializeField] private Button mapTabButton;
        [SerializeField] private Button missionsTabButton;
        [SerializeField] private Button formationsTabButton;
        [SerializeField] private Button jobsTabButton;
        [SerializeField] private Button factionsTabButton;

        /// <summary>Name of the child on each button that carries its lit art.</summary>
        /// <remarks>
        ///     RESTATED HERE RATHER THAN SHARED, because the patch that creates these overlays lives in the editor
        ///     assembly and a runtime assembly cannot reference it. The prefab is what actually ties the two names
        ///     together, and that patch's verification reads each overlay back by this name - so a rename that
        ///     missed one side would fail there rather than silently stop lighting the live control.
        /// </remarks>
        private const string SelectedOverlayName = "Selected";

        private DayNightController _dayNight;

        // ── State ─────────────────────────────────────────────────────────────

        private WorldHUDController _hud;
        private float _speed = 1f;
        private TimeSystem _timeSystem;
        private int _lastDisplayedDay = -1;
        private int _lastDisplayedHour = -1;
        private int _lastDisplayedMinute = -1;

        // ── Unity ─────────────────────────────────────────────────────────────

        private void Awake()
        {
            _hud = GetComponentInParent<WorldHUDController>();
        }

        private void Start()
        {
            _timeSystem = FindFirstObjectByType<TimeSystem>();
            _dayNight = DayNightController.Instance;

            ResolveTimeButtonsIfMissing();
            ResolveTabButtonsIfMissing();

            squadTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Squad));
            inventoryTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Inventory));
            craftingTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Crafting));
            mapTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Map));
            missionsTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Missions));
            formationsTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Formations));
            jobsTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Jobs));
            factionsTabButton?.onClick.AddListener(() => _hud?.OpenTab(WorldHUDController.TabId.Factions));

            pauseButton?.onClick.AddListener(TogglePause);
            speed1XButton?.onClick.AddListener(() => ApplySpeed(1f));
            speed2XButton?.onClick.AddListener(() => ApplySpeed(2f));
            speed4XButton?.onClick.AddListener(() => ApplySpeed(4f));

            RefreshSpeedHighlights();

            // Sync the tab art to the HUD's ACTUAL state, not to a change event.
            // SetActiveTabHighlight is otherwise only called from ApplyTab, which runs when a tab CHANGES — so
            // on a fresh join, where ActiveTab is still None and nothing has changed yet, the tab overlays kept
            // whatever the prefab baked in and the bar claimed a panel that was shut. Passing ActiveTab here
            // means the initial state is derived rather than inherited.
            SetActiveTabHighlight(_hud != null ? _hud.ActiveTab : WorldHUDController.TabId.None);
        }

        private void ResolveTimeButtonsIfMissing()
        {
            var buttons = GetComponentsInChildren<Button>(true);
            if (buttons == null || buttons.Length == 0) return;

            pauseButton ??= FindButton(buttons, "PauseButton", "Pause");
            speed1XButton ??= FindButton(buttons, "Speed1xButton", "Speed1XButton", "Speed1x", "Speed1X", "1x",
                "1X", "Btn_1x");
            speed2XButton ??= FindButton(buttons, "Speed2xButton", "Speed2XButton", "Speed2x", "Speed2X", "2x",
                "2X", "Btn_2x");
            speed4XButton ??= FindButton(buttons, "Speed4xButton", "Speed4XButton", "Speed4x", "Speed4X", "4x",
                "4X", "Btn_4x");
        }

        private void ResolveTabButtonsIfMissing()
        {
            var buttons = GetComponentsInChildren<Button>(true);
            if (buttons == null || buttons.Length == 0) return;

            squadTabButton ??= FindButton(buttons, "Tab_Squad");
            inventoryTabButton ??= FindButton(buttons, "Tab_Inventory");
            craftingTabButton ??= FindButton(buttons, "Tab_Crafting");
            mapTabButton ??= FindButton(buttons, "Tab_Map");
            missionsTabButton ??= FindButton(buttons, "Tab_Missions");
            formationsTabButton ??= FindButton(buttons, "Tab_Formations");
            jobsTabButton ??= FindButton(buttons, "Tab_Jobs");
            factionsTabButton ??= FindButton(buttons, "Tab_Factions", "Tab_Faction");
        }

        private static Button FindButton(Button[] buttons, params string[] names)
        {
            for (var i = 0; i < buttons.Length; i++)
            {
                var btn = buttons[i];
                if (btn == null) continue;

                var n = btn.name;
                for (var j = 0; j < names.Length; j++)
                {
                    if (string.Equals(n, names[j], StringComparison.Ordinal)) return btn;
                }
            }

            return null;
        }

        private void Update()
        {
            // Space = toggle pause (Space is dodge while a unit is directly controlled)
            var kb = Keyboard.current;
            if (kb != null && kb.spaceKey.wasPressedThisFrame && !DirectControlRegistry.HasActive)
                TogglePause();

            // Refresh day-time label (string rebuilt only when the displayed minute changes).
            if (_dayNight == null) _dayNight = DayNightController.Instance;
            if (dayTimeText == null || _dayNight == null) return;

            var day = _dayNight.DayNumber;
            var h = Mathf.FloorToInt(_dayNight.CurrentHour);
            var m = Mathf.FloorToInt((_dayNight.CurrentHour - h) * 60f);

            if (day == _lastDisplayedDay && h == _lastDisplayedHour && m == _lastDisplayedMinute) return;

            _lastDisplayedDay = day;
            _lastDisplayedHour = h;
            _lastDisplayedMinute = m;
            dayTimeText.text = $"DAY {day}  |  {h:00}:{m:00}";
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>Called by WorldHUDController whenever the active tab changes.</summary>
        public void SetActiveTabHighlight(WorldHUDController.TabId active)
        {
            SetSelected(squadTabButton, active == WorldHUDController.TabId.Squad);
            SetSelected(inventoryTabButton, active == WorldHUDController.TabId.Inventory);
            SetSelected(craftingTabButton, active == WorldHUDController.TabId.Crafting);
            SetSelected(mapTabButton, active == WorldHUDController.TabId.Map);
            SetSelected(missionsTabButton, active == WorldHUDController.TabId.Missions);
            SetSelected(formationsTabButton, active == WorldHUDController.TabId.Formations);
            SetSelected(jobsTabButton, active == WorldHUDController.TabId.Jobs);
            SetSelected(factionsTabButton, active == WorldHUDController.TabId.Factions);
        }

        // ── Internals ─────────────────────────────────────────────────────────

        private void TogglePause()
        {
            if (_timeSystem == null) return;

            // Build placement should remain interactive; ignore pause requests while it is active.
            if (_hud != null && _hud.IsBuildPlacementModeActive && !_timeSystem.IsPaused)
            {
                RefreshSpeedHighlights();
                return;
            }

            _timeSystem.TogglePause();
            RefreshSpeedHighlights();
        }

        private void ApplySpeed(float s)
        {
            if (_timeSystem == null) return;
            _speed = s;
            if (_timeSystem.IsPaused) _timeSystem.RequestResume();
            _timeSystem.SetTimeScale(s);

            RefreshSpeedHighlights();
        }

        private void RefreshSpeedHighlights()
        {
            var paused = _timeSystem != null && _timeSystem.IsPaused;

            if (_timeSystem != null && !paused)
            {
                var actualSpeed = _timeSystem.CurrentTimeScale;
                if (Mathf.Abs(actualSpeed - 1f) < 0.05f) _speed = 1f;
                else if (Mathf.Abs(actualSpeed - 2f) < 0.05f) _speed = 2f;
                else if (Mathf.Abs(actualSpeed - 4f) < 0.05f) _speed = 4f;
                else _speed = actualSpeed;
            }

            SetSelected(pauseButton, paused);
            SetSelected(speed1XButton, !paused && Mathf.Approximately(_speed, 1f));
            SetSelected(speed2XButton, !paused && Mathf.Approximately(_speed, 2f));
            SetSelected(speed4XButton, !paused && Mathf.Approximately(_speed, 4f));
        }

        /// <summary>
        ///     Shows or hides a button's lit art.
        /// </summary>
        /// <remarks>
        ///     THE LIVE CONTROL IS A SPRITE, NOT A TINT. Both rows used to multiply their Image by a colour - a green
        ///     - which read fine over a flat fill and would have turned the button art to mud the moment a sprite was
        ///     bound to it. Every button now carries both of its states and only one of them is enabled, so what
        ///     changes is the art itself.
        /// </remarks>
        private static void SetSelected(Button btn, bool on)
        {
            if (!btn) return;

            var overlay = btn.transform.Find(SelectedOverlayName);
            if (overlay != null) overlay.gameObject.SetActive(on);
        }
    }
}