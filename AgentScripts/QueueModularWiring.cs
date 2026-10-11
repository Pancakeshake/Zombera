using UnityEngine;

namespace AgentScripts
{
    /// <summary>Queues the building door/window retrofit. Kept as a file because the expression contains a
    /// string of its own and PowerShell would strip the quotes if passed inline.</summary>
    public static class QueueModularWiring
    {
        public static void Run()
        {
            var message = Zombera.Editor.ModularBuildingWiringJob.Queue();
            Debug.Log("[QueueModularWiring] " + message);
        }
    }
}
