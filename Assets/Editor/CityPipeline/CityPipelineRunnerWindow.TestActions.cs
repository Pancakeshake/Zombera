// CityPipelineRunnerWindow.TestActions.cs
// UI half of the Tests tab's "Play-mode test actions" section: gate HelpBox, four foldout groups
// (Spawn / Player / World / Wanted), and the last result line. The actions themselves live in
// HubTestActions*.cs so this file only decides what is enabled and where the result is shown.
#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Editor
{
    public sealed partial class CityPipelineRunnerWindow
    {
        [NonSerialized] private string _lastTestActionResult = string.Empty;
        [SerializeField] private bool _spawnActionsExpanded = true;
        [SerializeField] private bool _playerActionsExpanded = true;
        [SerializeField] private bool _worldActionsExpanded = true;
        [SerializeField] private bool _wantedActionsExpanded = true;

        private void DrawPlayModeTestActions()
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Play-mode test actions", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "These actions run against the live play session only. They are disabled unless the " +
                "editor is in Play mode and the world state is Playing.",
                MessageType.Info);

            var gateReason = ResolvePlayModeTestActionGateReason();
            if (gateReason != null)
                EditorGUILayout.HelpBox(gateReason, MessageType.Warning);

            var enabled = gateReason == null;
            DrawSpawnActions(enabled);
            DrawPlayerActions(enabled);
            DrawWorldActions(enabled);
            DrawWantedActions(enabled);

            if (!string.IsNullOrEmpty(_lastTestActionResult))
                EditorGUILayout.LabelField(_lastTestActionResult, EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawSpawnActions(bool enabled)
        {
            _spawnActionsExpanded = EditorGUILayout.Foldout(_spawnActionsExpanded, "Spawn", true);
            if (!_spawnActionsExpanded)
                return;

            using (new EditorGUI.DisabledGroupScope(!enabled))
            {
                if (GUILayout.Button("Spawn 10 zombies near player"))
                    RunPlayModeTestAction(HubTestActions.SpawnZombiesNearPlayer);

                if (GUILayout.Button("Spawn horse next to player"))
                    RunPlayModeTestAction(HubTestActions.SpawnHorseNextToPlayer);
            }
        }

        private void DrawPlayerActions(bool enabled)
        {
            _playerActionsExpanded = EditorGUILayout.Foldout(_playerActionsExpanded, "Player", true);
            if (!_playerActionsExpanded)
                return;

            using (new EditorGUI.DisabledGroupScope(!enabled))
            {
                if (GUILayout.Button("Give player guns + ammo"))
                    RunPlayModeTestAction(HubTestActions.GivePlayerGunsAndAmmo);

                if (GUILayout.Button("Give melee weapon"))
                    RunPlayModeTestAction(HubTestActions.GivePlayerMeleeWeapon);

                if (GUILayout.Button("Heal player"))
                    RunPlayModeTestAction(HubTestActions.HealPlayer);

                if (GUILayout.Button("Kill player (test)"))
                    RunPlayModeTestAction(HubTestActions.KillPlayer);

                if (GUILayout.Button("Teleport to nearest house door"))
                    RunPlayModeTestAction(HubTestActions.TeleportToNearestHouseDoor);
            }
        }

        private void DrawWorldActions(bool enabled)
        {
            _worldActionsExpanded = EditorGUILayout.Foldout(_worldActionsExpanded, "World", true);
            if (!_worldActionsExpanded)
                return;

            using (new EditorGUI.DisabledGroupScope(!enabled))
            {
                if (GUILayout.Button("Set 06:00"))
                    RunPlayModeTestAction(() => HubTestActions.SetTimeOfDay(6f));

                if (GUILayout.Button("Set 12:00"))
                    RunPlayModeTestAction(() => HubTestActions.SetTimeOfDay(12f));

                if (GUILayout.Button("Set 21:00"))
                    RunPlayModeTestAction(() => HubTestActions.SetTimeOfDay(21f));

                if (GUILayout.Button("Skip +3 h"))
                    RunPlayModeTestAction(HubTestActions.SkipThreeHours);

                if (GUILayout.Button("Clear nearby zombies (30 m)"))
                    RunPlayModeTestAction(HubTestActions.ClearNearbyZombies);

                if (GUILayout.Button("Recruit nearest survivor (30 m)"))
                    RunPlayModeTestAction(HubTestActions.RecruitNearestSurvivor);
            }
        }

        private void DrawWantedActions(bool enabled)
        {
            _wantedActionsExpanded = EditorGUILayout.Foldout(_wantedActionsExpanded, "Wanted", true);
            if (!_wantedActionsExpanded)
                return;

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledGroupScope(!enabled))
                {
                    if (GUILayout.Button("Wanted +1"))
                        RunPlayModeTestAction(() => HubTestActions.AdjustWanted(1));

                    if (GUILayout.Button("Wanted −1"))
                        RunPlayModeTestAction(() => HubTestActions.AdjustWanted(-1));
                }

                EditorGUILayout.LabelField(
                    HubTestActions.GetWantedLevelText(),
                    EditorStyles.miniBoldLabel,
                    GUILayout.Width(130f));
            }
        }

        private static string ResolvePlayModeTestActionGateReason()
        {
            var manager = GameManager.HasInstance ? GameManager.Instance : null;
            var stateName = manager != null ? manager.CurrentState.ToString() : null;
            return HubTestActionRules.GateReason(
                EditorApplication.isPlaying,
                manager != null,
                stateName);
        }

        private void RunPlayModeTestAction(Func<string> action)
        {
            string result;
            try
            {
                result = action();
            }
            catch (Exception exception)
            {
                result = HubTestActions.Failure(
                    "play-test-action",
                    exception.GetType().Name + ": " + exception.Message);
            }

            _lastTestActionResult = result;
            _sessionLog.Add(result);

            if (HubTestActions.IsFailure(result))
                Debug.LogWarning(result);
            else
                Debug.Log(result);

            Repaint();
        }
    }
}
#endif
