using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>Queues the InteriorPropConfig trim onto EditorJobQueue and returns immediately.</summary>
    public static class RunPropConfigTrim
    {
        public static void Run()
        {
            var error = InteriorPropConfigRoomFilter.Queue();
            if (error == null)
            {
                Debug.Log("[RunPropConfigTrim] queued");
                return;
            }

            Debug.LogError("[RunPropConfigTrim] refused: " + error);
        }
    }
}
