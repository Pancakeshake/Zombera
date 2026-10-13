using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>
    /// Queues the prop-config trim onto EditorJobQueue and returns immediately. Run through
    /// 'unity command run_script --entry ...', which reads the file directly and so survives the quoting
    /// that a shell argument would not.
    /// </summary>
    public static class QueuePropConfigTrim
    {
        public static void Run()
        {
            var error = InteriorPropConfigRoomFilter.Queue();
            Debug.Log(error == null
                ? "[QueuePropConfigTrim] queued"
                : "[QueuePropConfigTrim] refused: " + error);
        }
    }
}
