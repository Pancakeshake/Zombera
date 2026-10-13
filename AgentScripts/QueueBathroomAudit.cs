using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>Queues the bathroom layout audit and returns immediately.</summary>
    public static class QueueBathroomAudit
    {
        public static void Run()
        {
            var error = VerifyBathroomLayouts.Queue();
            Debug.Log(error == null ? "[QueueBathroomAudit] queued" : "[QueueBathroomAudit] refused: " + error);
        }
    }
}
