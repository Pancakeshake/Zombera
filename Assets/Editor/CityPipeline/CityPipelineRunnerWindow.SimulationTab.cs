#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Zombera.Environment;
using Zombera.Systems;
using Zombera.World.CityPipeline.WorldBuilder.Simulation;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.Editor
{
    /// <summary>
    ///     Development Hub — simulation clock advance via <see cref="WorldStateSimulationService"/>,
    ///     plus the play-mode control that advances the runtime <see cref="DayNightController"/>.
    /// </summary>
    public sealed partial class CityPipelineRunnerWindow
    {
        private static readonly GUIContent AdvanceDayContent = new(
            "Advance Day +1",
            "Adds one to DayNightController.DayNumber. Only available in Play Mode.");

        private WorldStateSimulationService _simulationService;
        private DayNightController _dayNight;
        private int _dayNumberToSet = 1;

        private void DrawSimulationTab()
        {
            DrawRuntimeDayControls();
            EditorGUILayout.Space(6f);

            var manager = ResolveStateManager();
            if (manager == null)
            {
                EditorGUILayout.HelpBox(
                    "Assign a CityPrefabRoadNetworkBuilder and provision the World Builder stack.",
                    MessageType.Warning);
                return;
            }

            if (!manager.HasState)
            {
                EditorGUILayout.HelpBox("No WorldState loaded. Run the Build pipeline first.", MessageType.Info);
                return;
            }

            DrawSimulationSummary(manager);
            EditorGUILayout.Space(6f);

            if (GUILayout.Button("Initialize Simulation Service"))
                InitializeSimulationService(manager);

            using (new EditorGUI.DisabledGroupScope(_simulationService == null))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("+1 Hour"))
                    AdvanceSimulation(1);
                if (GUILayout.Button("+1 Day"))
                    AdvanceSimulation(24);
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("+7 Days"))
                    AdvanceSimulation(24 * 7);
                if (GUILayout.Button("+30 Days"))
                    AdvanceSimulation(24 * 30);
                EditorGUILayout.EndHorizontal();

                if (GUILayout.Button("+1 Year"))
                    AdvanceSimulation(24 * 365);
            }
        }

        /// <summary>
        ///     The day/time control the hub was missing. The tab's existing "+1 Day" button advances the
        ///     world-state simulation clock (<see cref="WorldStateSimulationService"/>) stored in WorldState,
        ///     which gameplay never reads, so it cannot change the in-game day. That day lives on
        ///     <see cref="DayNightController.DayNumber"/> and gates the outbreak; this section drives it.
        ///     Disabled in edit mode because there is no runtime clock there.
        /// </summary>
        private void DrawRuntimeDayControls()
        {
            EditorGUILayout.LabelField("Runtime Day (DayNightController)", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.LabelField("Current Day", "—");
                    GUILayout.Button(AdvanceDayContent, GUILayout.Height(24f));
                }

                EditorGUILayout.HelpBox(
                    "Enter Play Mode to advance DayNightController.DayNumber.",
                    MessageType.Info);
                return;
            }

            var dayNight = ResolveDayNight();
            if (dayNight == null)
            {
                EditorGUILayout.HelpBox(
                    "Play Mode is running, but no DayNightController is loaded.",
                    MessageType.Warning);
                return;
            }

            EditorGUILayout.LabelField("Current Day", dayNight.DayNumber.ToString());

            if (GUILayout.Button(AdvanceDayContent, GUILayout.Height(24f)))
                ApplyDay(dayNight, dayNight.DayNumber + 1);

            EditorGUILayout.BeginHorizontal();
            _dayNumberToSet = EditorGUILayout.IntField("Set Day", _dayNumberToSet);
            using (new EditorGUI.DisabledScope(_dayNumberToSet < 1 || _dayNumberToSet == dayNight.DayNumber))
            {
                if (GUILayout.Button("Apply", GUILayout.Width(64f)))
                    ApplyDay(dayNight, _dayNumberToSet);
            }

            EditorGUILayout.EndHorizontal();
        }

        /// <summary>
        ///     Returns the cached runtime clock. The draw path runs on every editor repaint, so it must not
        ///     search the scene; a null cache (first draw, or the fake-null after exiting Play Mode) is the
        ///     only case that touches the static instance, and a domain reload clears the field anyway.
        /// </summary>
        private DayNightController ResolveDayNight()
        {
            if (_dayNight != null)
                return _dayNight;

            _dayNight = DayNightController.Instance;
            if (_dayNight != null)
                _dayNumberToSet = _dayNight.DayNumber;

            return _dayNight;
        }

        private void ApplyDay(DayNightController dayNight, int targetDay)
        {
            var previous = dayNight.DayNumber;
            dayNight.SetDayNumber(targetDay);
            _dayNumberToSet = dayNight.DayNumber;

            // Read the same derived gate gameplay uses. OutbreakGate refreshes its cached day from the
            // clock whenever the clock is already resolved, so this reflects the post-advance day.
            var gate = OutbreakGate.AllowsSpawning ? "open" : "closed";
            Debug.Log("[DevHub] Day " + previous + " -> " + dayNight.DayNumber + " (outbreak gate: " + gate + ")");
            Repaint();
        }

        private void DrawSimulationSummary(WorldStateManager manager)
        {
            EditorGUILayout.LabelField("Simulation", EditorStyles.boldLabel);
            var counts = CountEntities(manager);
            EditorGUILayout.LabelField("Current Hour", counts.CurrentHour.ToString());
            EditorGUILayout.LabelField("Pending Events", counts.PendingEvents.ToString());
            EditorGUILayout.LabelField("Event History", counts.EventHistory.ToString());
            EditorGUILayout.LabelField(
                "Service",
                _simulationService != null ? "Initialized" : "Not initialized");
        }

        private void InitializeSimulationService(WorldStateManager manager)
        {
            _simulationService = new WorldStateSimulationService(manager);
            _sessionLog.Add("Simulation service initialized.");
            Repaint();
        }

        private void AdvanceSimulation(int hours)
        {
            if (_simulationService == null)
            {
                EditorUtility.DisplayDialog("Simulation", "Initialize the simulation service first.", "OK");
                return;
            }

            if (!_simulationService.AdvanceHours(hours, out var changes, out var report))
            {
                var detail = report?.Errors.Count > 0
                    ? string.Join("\n", report.Errors)
                    : "Advance failed.";
                EditorUtility.DisplayDialog("Simulation", detail, "OK");
                return;
            }

            var delta = changes?.UpdatedEntityIds?.Count ?? 0;
            _sessionLog.Add("Advanced simulation +" + hours + "h — updated " + delta + " entit(y/ies).");
            Repaint();
        }
    }
}
#endif
