using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Queues the bathroom layout prefab build onto EditorJobQueue and returns immediately.
    /// Deliberately a file, not an inline --code argument: both powershell -File and a .cmd wrapper
    /// strip embedded quotes before the script runs, so a string literal in the argument arrives broken.
    /// </summary>
    public static class QueueBathroomLayoutBuild
    {
        public static void Run()
        {
            var error = Zombera.Editor.RoomLayoutPrefabBuilder.Queue();
            if (error == null)
            {
                Debug.Log("[QueueBathroomLayoutBuild] queued");
                return;
            }

            Debug.LogError("[QueueBathroomLayoutBuild] refused: " + error);
        }
    }
}
