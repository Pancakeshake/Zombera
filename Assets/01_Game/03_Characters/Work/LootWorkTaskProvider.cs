using System.Collections.Generic;
using Zombera.Debugging;
using Zombera.Inventory;

namespace Zombera.Characters.Work
{
    public sealed class LootWorkTaskProvider : IWorkTaskProvider
    {
        private const string TaskIdPrefix = "loot:";

        private static readonly Dictionary<int, string> TaskIdCache = new();

        public void CollectAvailableTasks(List<WorkTaskDescriptor> buffer)
        {
            using (PerfTrace.Measure("Work: collect loot", null, log: false))
            {
                var containers = LootContainer.Active;

                for (var i = 0; i < containers.Count; i++)
                {
                    var container = containers[i];
                    if (container == null || !container.HasLootRemaining()) continue;

                    buffer.Add(new WorkTaskDescriptor(
                        BuildTaskId(container),
                        WorkJobType.Looting,
                        container.transform.position,
                        urgency: container.HasGeneratedLoot ? 1.5f : 1f,
                        sourceInstanceId: container.GetInstanceID()));
                }
            }
        }

        /// <summary>
        ///     Builds the stable "loot:&lt;instanceId&gt;" task id, formatting it once per container instance.
        /// </summary>
        public static string BuildTaskId(LootContainer container)
        {
            if (container == null) return string.Empty;

            var instanceId = container.GetInstanceID();
            if (TaskIdCache.TryGetValue(instanceId, out var taskId)) return taskId;

            taskId = TaskIdPrefix + instanceId;
            TaskIdCache[instanceId] = taskId;
            return taskId;
        }

        public static LootContainer ResolveContainer(WorkTaskDescriptor task)
        {
            if (!task.IsValid || task.jobType != WorkJobType.Looting) return null;

            if (task.sourceInstanceId != 0
                && LootContainer.TryGetActive(task.sourceInstanceId, out var source))
                return source;

            if (!task.taskId.StartsWith(TaskIdPrefix, System.StringComparison.Ordinal)) return null;

            var idText = task.taskId.Substring(TaskIdPrefix.Length);
            if (!int.TryParse(idText, out var instanceId)) return null;

            return LootContainer.TryGetActive(instanceId, out var container) ? container : null;
        }
    }
}
