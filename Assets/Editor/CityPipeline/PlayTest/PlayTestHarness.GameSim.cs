#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.PlayTest
{
    public static partial class PlayTestHarness
    {
        public const string GameSimKey = "Zombera.PlayTest.GameSim";
        public const string GameSimRouteKey = "Zombera.PlayTest.GameSimRoute";
        public const string GameSimSecondsKey = "Zombera.PlayTest.GameSimSeconds";

        /// <summary>Arms the game-sim mode; route mode ends after the deterministic loop.</summary>
        public static string ArmGameSim(bool route, int seconds = 120, string label = null)
        {
            ClearGameSimRunFlags();

            var settleSeconds = route ? Mathf.Max(1, seconds + 15) : DefaultSettleSeconds;
            var runLabel = label ?? (route ? "gamesim-route" : "gamesim-fly");
            var result = Arm(runLabel, settleSeconds, true, false, true, !route);
            if (!result.StartsWith("QUEUED", StringComparison.Ordinal)) return result;

            SessionState.SetBool(GameSimKey, true);
            SessionState.SetBool(GameSimRouteKey, route);
            SessionState.SetInt(GameSimSecondsKey, Mathf.Max(0, seconds));
            return result;
        }

        internal static void ClearGameSimRunFlags()
        {
            SessionState.EraseBool(GameSimKey);
            SessionState.EraseBool(GameSimRouteKey);
            SessionState.EraseInt(GameSimSecondsKey);
            ClearVfxAbRunFlags();
        }

        [MenuItem("Tools/Zombera/Game Sim/Play (free fly)")]
        private static void MenuGameSimPlay() => Debug.Log("[PlayTestHarness] " + ArmGameSim(false, 0));

        [MenuItem("Tools/Zombera/Game Sim/Measure fly route")]
        private static void MenuGameSimRoute() => Debug.Log("[PlayTestHarness] " + ArmGameSim(true, 120));
    }
}
#endif
