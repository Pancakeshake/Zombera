using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Interaction;
using Zombera.Inventory;

namespace Zombera.AgentProbes
{
    /// <summary>
    ///     Read-only walk-to recorder (play mode): a coroutine on the player logs state changes and a heartbeat
    ///     for 60 s; it orders, stops, executes and saves nothing.
    /// </summary>
    public static class WalkToRecorder
    {
        private const string ProbeName = "WalkToRecorderProbe";
        private const string OutFile = "artifacts/inventory-probe/walkto-recorder.txt";

        public static string Begin()
        {
            if (!Application.isPlaying) return "RECORDER refused playing=False";
            if (GameObject.Find(ProbeName) != null) return "RECORDER already";
            var player = Player();
            var controller = player == null ? null : player.Controller;
            if (controller == null) return "RECORDER refused no-player";

            var marker = new GameObject(ProbeName);
            Write("BEGIN t=" + F2(Time.unscaledTime) + " frame=" + Time.frameCount);
            player.StartCoroutine(Run(player, controller, player.GetComponent<NavMeshAgent>(), marker));
            return "RECORDER started";
        }

        private static IEnumerator Run(Unit player, UnitController controller, NavMeshAgent agent, GameObject marker)
        {
            const float durationSeconds = 60f;
            const int maxLines = 200;
            var text = new StringBuilder(256);
            var startedAt = Time.unscaledTime;
            var nextHeartbeat = startedAt + 5f;
            var lines = 0;
            var hasLast = false;
            var lastPending = false;
            var lastHasMoveTarget = false;
            var lastMoving = false;
            var lastSearching = false;

            while (true)
            {
                yield return null;
                var now = Time.unscaledTime;
                if (now - startedAt >= durationSeconds) break;

                var pending = InteractionPending.IsActive;
                var hasMoveTarget = controller.HasMoveTarget;
                var moving = controller.IsMoving;
                var searching = InventoryWorld.Search.IsRunning;
                var changed = !hasLast || pending != lastPending || hasMoveTarget != lastHasMoveTarget ||
                              moving != lastMoving || searching != lastSearching;
                if (changed)
                {
                    lastPending = pending;
                    lastHasMoveTarget = hasMoveTarget;
                    lastMoving = moving;
                    lastSearching = searching;
                    hasLast = true;
                    Write(Sample(text, player, controller, agent, pending, hasMoveTarget, moving, searching));
                    if (++lines >= maxLines) break;
                }

                if (now < nextHeartbeat) continue;
                nextHeartbeat = now + 5f;
                Write("HEARTBEAT t=" + F2(now) + " frame=" + Time.frameCount + " lines=" + lines);
            }

            Write("END lines=" + lines);
            if (marker != null) Object.Destroy(marker);
        }

        private static string Sample(StringBuilder text, Unit player, UnitController controller, NavMeshAgent agent,
            bool pending, bool hasMoveTarget, bool moving, bool searching)
        {
            text.Clear();
            text.Append("t=").Append(F2(Time.unscaledTime)).Append(" frame=").Append(Time.frameCount)
                .Append(" pending=").Append(pending).Append(" hasMoveTarget=").Append(hasMoveTarget)
                .Append(" moving=").Append(moving).Append(" searching=").Append(searching)
                .Append(" moveTarget=").Append(Vec(controller.MoveTarget))
                .Append(" player=").Append(Vec(player.transform.position));
            if (agent == null || !agent.isOnNavMesh)
                text.Append(" agentStopped=none agentHasPath=none agentPathPending=none pathStatus=none");
            else
                text.Append(" agentStopped=").Append(agent.isStopped).Append(" agentHasPath=").Append(agent.hasPath)
                    .Append(" agentPathPending=").Append(agent.pathPending).Append(" pathStatus=").Append(agent.pathStatus);
            return text.ToString();
        }

        private static void Write(string line)
        {
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
        }

        private static Unit Player()
        {
            foreach (var unit in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (unit.Role == UnitRole.Player) return unit;
            return null;
        }

        private static string F2(float value) => value.ToString("F2", CultureInfo.InvariantCulture);
        private static string Vec(Vector3 value) => F2(value.x) + "," + F2(value.y) + "," + F2(value.z);
    }
}
