using UnityEngine;

namespace AgentScripts
{
    /// <summary>Queues the read-only prop LOD/performance audit. A file rather than an inline -Eval because
    /// the call carries a string literal, which PowerShell would strip at the -File boundary.</summary>
    public static class QueuePropLodAudit
    {
        public static void Run()
        {
            var message = Zombera.Editor.PropLodAuditJob.Queue();
            Debug.Log("[QueuePropLodAudit] " + message);
        }
    }
}
