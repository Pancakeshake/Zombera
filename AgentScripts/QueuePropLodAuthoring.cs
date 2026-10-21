using UnityEngine;

namespace AgentScripts
{
    /// <summary>Queues the prop cull-LOD authoring pass. A file rather than an inline -Eval because the call
    /// carries string literals that PowerShell would strip at the -File boundary.</summary>
    public static class QueuePropLodAuthoring
    {
        /// <summary>Dry run: reports what would change and writes nothing.</summary>
        public static void DryRun()
        {
            var message = Zombera.Editor.PropLodAuthoringTool.Queue(null, true);
            Debug.Log("[QueuePropLodAuthoring] DRY RUN " + message);
        }

        public static void Run()
        {
            var message = Zombera.Editor.PropLodAuthoringTool.Queue();
            Debug.Log("[QueuePropLodAuthoring] " + message);
        }
    }
}
