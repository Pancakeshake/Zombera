using UnityEngine;
using Zombera.Editor;

namespace AgentScripts
{
    /// <summary>Queues staging a building with a camera framed on its bathroom.</summary>
    public static class QueueBathroomPreview
    {
        public static void Run()
        {
            var error = VerifyBathroomLayoutView.Queue();
            Debug.Log(error == null ? "[QueueBathroomPreview] queued" : "[QueueBathroomPreview] refused: " + error);
        }
    }
}
