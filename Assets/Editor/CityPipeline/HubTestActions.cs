// HubTestActions.cs
// Shared plumbing for the Development Hub Tests tab's play-mode actions.
//
// These actions run against the live play session only; every entry point re-checks the gate
// (play mode + GameManager + GameState.Playing) before touching the world, because the window may
// have drawn its buttons a frame before the state changed. Each action returns exactly one result
// line; the UI writes it to _sessionLog and to the console. No scene, asset or save state is written.
#if UNITY_EDITOR
using System;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Editor
{
    /// <summary>
    ///     Play-mode smoke actions for the Development Hub. Every action is public so an external
    ///     proof script can call the exact same path as the buttons; every result is one deterministic
    ///     line prefixed with <c>[HubTestActions]</c>. Failures never throw and are logged as warnings.
    /// </summary>
    public static partial class HubTestActions
    {
        private const string ActionSpawnZombies = "spawn-zombies";
        private const string ActionClearZombies = "clear-zombies";
        private const string ActionSpawnHorse = "spawn-horse";
        private const string ActionGiveGuns = "give-guns";
        private const string ActionGiveMelee = "give-melee";
        private const string ActionHealPlayer = "heal-player";
        private const string ActionKillPlayer = "kill-player";
        private const string ActionTeleportDoor = "teleport-door";
        private const string ActionSetTime = "set-time";
        private const string ActionSkipHours = "skip-hours";
        private const string ActionRecruit = "recruit";
        private const string ActionWanted = "wanted";

        internal static bool IsFailure(string result)
        {
            return result != null &&
                   result.StartsWith(
                       HubTestActionRules.LogPrefix + " " + HubTestActionRules.FailureMarker + " ",
                       StringComparison.Ordinal);
        }

        internal static string Failure(string action, string reason)
        {
            return HubTestActionRules.FormatResult(
                HubTestActionRules.FailureMarker + " " + action,
                ("reason", reason));
        }

        /// <summary>
        ///     The shared play-mode gate used by the UI and by every action body.
        ///     Returns null when actions are allowed, otherwise the reason to show/log.
        /// </summary>
        private static string ResolveGateReason(out GameManager manager)
        {
            manager = GameManager.HasInstance ? GameManager.Instance : null;
            var stateName = manager != null ? manager.CurrentState.ToString() : null;
            return HubTestActionRules.GateReason(
                EditorApplication.isPlaying,
                manager != null,
                stateName);
        }

        /// <summary>
        ///     The canonical player lookup: the directly controlled unit first, then the same
        ///     UnitManager player-role lookup the c8 gun probe uses, then a scene scan.
        /// </summary>
        private static Unit ResolvePlayer()
        {
            var direct = DirectControlRegistry.Current;
            if (direct != null)
                return direct;

            if (UnitManager.HasInstance)
            {
                var first = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
                if (first != null)
                    return first;

                var players = UnitManager.Instance.GetUnitsByRole(UnitRole.Player);
                if (players != null && players.Count > 0 && players[0] != null)
                    return players[0];
            }

            var all = UnityEngine.Object.FindObjectsByType<Unit>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (var i = 0; i < all.Length; i++)
                if (all[i] != null && all[i].Role == UnitRole.Player)
                    return all[i];

            return null;
        }

        private static string FormatFloat(float value)
        {
            return value.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static string FormatVector(Vector3 value)
        {
            return value.x.ToString("F1", CultureInfo.InvariantCulture) + "," +
                   value.y.ToString("F1", CultureInfo.InvariantCulture) + "," +
                   value.z.ToString("F1", CultureInfo.InvariantCulture);
        }
    }
}
#endif
