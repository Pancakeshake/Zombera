#if UNITY_EDITOR
// PlayTestHorde.cs
// Play-test option for the materialization-cap perf check. After the world joins it sets
// ZombieCap to N, spawns an N-zombie horde next to the player in small batches, then logs
// ReadyMarker so a marker-gated settle window (PlayTestHarness.ArmAfterLogMarker) measures
// the fully materialized horde. A census line is logged every few seconds during the window.
// SessionState only: nothing is saved, and the key is erased when play mode ends.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core;
using Zombera.Data;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Editor.PlayTest
{
    [InitializeOnLoad]
    public static class PlayTestHorde
    {
        public const string CountKey = "Zombera.PlayTest.HordeCount";
        public const string ReadyMarker = "[PlayTestHorde] ready";

        private const int BatchSize = 25;
        // Time, not batch count: batches run every editor update, so 40 stalls passed in well under the
        // seconds the NavMesh near the player can still need after join (o6r-b-500 run 225157 gave up at live=1).
        private const double StallTimeoutSeconds = 60.0;
        private const int MarkerTimeoutSeconds = 180;
        private const double JoinDelaySeconds = 2.0;
        private const double CensusIntervalSeconds = 5.0;
        private const float HordeOffset = 30f;
        private const float HordeRadius = 20f;

        private static readonly List<ZombieType> _types = new(8);
        private static double _joinedAt = -1.0;
        private static double _nextCensusAt;
        private static int _stalledBatches;
        private static double _lastProgressAt = -1.0;
        private static bool _ready;

        static PlayTestHorde()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            if (SessionState.GetInt(CountKey, 0) > 0)
            {
                EditorApplication.update += OnEditorUpdate;
            }
        }

        /// <summary>Arms one marker-gated play-test run with an N-zombie horde. Returns the harness reply.</summary>
        /// <param name="minSecondsAfterJoin">Settle also waits this long after join, so world-spawn finalization stays out of the window.</param>
        public static string Arm(int count, string label, int settleSeconds, bool perfTrace, int minSecondsAfterJoin = 1)
        {
            if (count <= 0) return "REFUSED: horde count must be positive.";

            SessionState.SetInt(CountKey, count);
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            var reply = PlayTestHarness.ArmAfterLogMarker(label, settleSeconds, perfTrace, ReadyMarker, minSecondsAfterJoin, MarkerTimeoutSeconds);
            if (reply.StartsWith("REFUSED")) Disarm();
            return reply + " horde=" + count;
        }

        /// <summary>Erases the horde key and stops polling.</summary>
        public static string Disarm()
        {
            SessionState.EraseInt(CountKey);
            EditorApplication.update -= OnEditorUpdate;
            // Enter Play Mode Options skip the domain reload, so statics survive into the next run.
            _ready = false;
            _joinedAt = -1.0;
            _stalledBatches = 0;
            _lastProgressAt = -1.0;
            return "disarmed: horde key cleared (not saved)";
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode) Disarm();
        }

        private static void OnEditorUpdate()
        {
            if (!EditorApplication.isPlaying) return;

            var manager = ZombieManager.Instance;
            if (_ready)
            {
                LogCensusIfDue(manager);
                return;
            }

            var player = ResolvePlayer();
            if (!IsJoined(manager, player)) return;

            var now = EditorApplication.timeSinceStartup;
            if (_joinedAt < 0.0) _joinedAt = now;
            if (now - _joinedAt < JoinDelaySeconds) return;

            SpawnBatch(manager, player);
        }

        private static bool IsJoined(ZombieManager manager, Unit player)
        {
            if (manager == null || player == null || !GameManager.HasInstance) return false;
            return GameManager.Instance.CurrentState == GameState.Playing;
        }

        private static void SpawnBatch(ZombieManager manager, Unit player)
        {
            var target = SessionState.GetInt(CountKey, 0);
            if (ZombieCap.HardCap != target)
            {
                ZombieCap.Configure(target);
                OpenGateIfClosed();
            }

            var before = manager.ActiveZombieCount;
            var missing = target - before;
            var type = ResolveType(manager);
            var now = EditorApplication.timeSinceStartup;
            if (_lastProgressAt < 0.0) _lastProgressAt = now;
            if (missing <= 0 || type == null || now - _lastProgressAt > StallTimeoutSeconds)
            {
                MarkReady(manager, target);
                return;
            }

            var center = player.transform.position + new Vector3(HordeOffset, 0f, 0f);
            manager.SpawnZombieWave(type, center, Mathf.Min(BatchSize, missing), HordeRadius);
            if (manager.ActiveZombieCount <= before) _stalledBatches++;
            else _lastProgressAt = now;
        }

        private static void MarkReady(ZombieManager manager, int target)
        {
            _ready = true;
            _nextCensusAt = EditorApplication.timeSinceStartup + CensusIntervalSeconds;
            Debug.Log(ReadyMarker + " target=" + target + " live=" + manager.ActiveZombieCount
                + " cap=" + ZombieCap.HardCap + " stalledBatches=" + _stalledBatches);
        }

        private static void LogCensusIfDue(ZombieManager manager)
        {
            var now = EditorApplication.timeSinceStartup;
            if (manager == null || now < _nextCensusAt) return;

            _nextCensusAt = now + CensusIntervalSeconds;
            Debug.Log("[PlayTestHorde] census live=" + manager.ActiveZombieCount + " cap=" + ZombieCap.HardCap);
        }

        private static ZombieType ResolveType(ZombieManager manager)
        {
            _types.Clear();
            return manager.CollectConfiguredZombieTypes(_types) > 0 ? _types[0] : null;
        }

        // Same session-only override HubTestActions uses: a closed gate refuses every spawn.
        private static void OpenGateIfClosed()
        {
            if (OutbreakGate.AllowsSpawning) return;
            OutbreakGate.SetTestOverrideStartDay(OutbreakGate.CurrentDay);
        }

        private static Unit ResolvePlayer()
        {
            if (DirectControlRegistry.Current != null) return DirectControlRegistry.Current;
            return UnitManager.HasInstance ? UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player) : null;
        }
    }
}
#endif
