#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.World.GameSim;

namespace Zombera.Editor.PlayTest
{
    public static partial class PlayTestRecorder
    {
        private static bool _gameSim;
        private static bool _gameSimRoute;
        private static int _gameSimSeconds;

        private static void LoadGameSimOptions()
        {
            _gameSim = SessionState.GetBool(PlayTestHarness.GameSimKey, false);
            _gameSimRoute = SessionState.GetBool(PlayTestHarness.GameSimRouteKey, false);
            _gameSimSeconds = SessionState.GetInt(PlayTestHarness.GameSimSecondsKey, 120);
        }

        private static void BeginGameSimIfArmed()
        {
            if (!_gameSim) return;

            GameSimMode.Requested = true;
            GameSimMode.Route = _gameSimRoute;
            GameSimMode.RouteSeconds = Mathf.Max(1f, _gameSimSeconds);
            GameSimMode.OutDir = PlayTestReportWriter.RunDirectory(_runId);
            GameSimMode.ReportPath = Path.Combine(GameSimMode.OutDir, "gamesim-fps.txt");
            GameSimMode.Begin();
        }

        private static bool GameSimRouteComplete() =>
            _gameSim && _gameSimRoute && GameSimMode.Finished;

        private static void ClearGameSimRunFlags() => PlayTestHarness.ClearGameSimRunFlags();

        private static void AppendGameSimSummary(System.Text.StringBuilder builder)
        {
            if (_gameSim) builder.Append(" gameSimReport=").Append(GameSimMode.ReportPath ?? string.Empty);
        }
    }
}
#endif
