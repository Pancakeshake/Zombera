using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>Queues the end-to-end bathroom layout verification.</summary>
    public static class QueueBathroomVerify
    {
        public static void Run()
        {
            var error = VerifyBathroomLayoutRun.Queue();
            Debug.Log(error == null ? "[QueueBathroomVerify] queued" : "[QueueBathroomVerify] refused: " + error);
        }
    }
}
