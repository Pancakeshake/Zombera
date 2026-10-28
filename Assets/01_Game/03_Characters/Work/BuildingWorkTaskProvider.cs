using System.Collections.Generic;
using Zombera.BaseBuilding;
using Zombera.Debugging;

namespace Zombera.Characters.Work
{
    public sealed class BuildingWorkTaskProvider : IWorkTaskProvider
    {
        private const string TaskIdPrefix = "build:";

        private static readonly Dictionary<int, string> TaskIdCache = new();

        private readonly List<ConstructionJob> _jobScratch = new();

        public void CollectAvailableTasks(List<WorkTaskDescriptor> buffer)
        {
            using (PerfTrace.Measure("Work: collect building", null, log: false))
            {
                _jobScratch.Clear();

                var active = ConstructionJob.Active;
                for (var i = 0; i < active.Count; i++)
                {
                    var job = active[i];
                    if (job == null || job.IsCompleted) continue;
                    _jobScratch.Add(job);
                }

                for (var i = 0; i < _jobScratch.Count; i++)
                {
                    var job = _jobScratch[i];
                    var position = job.TargetBlueprint != null
                        ? job.TargetBlueprint.transform.position
                        : job.transform.position;

                    buffer.Add(new WorkTaskDescriptor(
                        BuildTaskId(job),
                        WorkJobType.Building,
                        position,
                        urgency: job.HasAllMaterials ? 2f : 1f,
                        sourceInstanceId: job.GetInstanceID()));
                }
            }
        }

        /// <summary>
        ///     Builds the stable "build:&lt;instanceId&gt;" task id, formatting it once per job instance.
        /// </summary>
        public static string BuildTaskId(ConstructionJob job)
        {
            if (job == null) return string.Empty;

            var instanceId = job.GetInstanceID();
            if (TaskIdCache.TryGetValue(instanceId, out var taskId)) return taskId;

            taskId = TaskIdPrefix + instanceId;
            TaskIdCache[instanceId] = taskId;
            return taskId;
        }

        public static ConstructionJob ResolveJob(WorkTaskDescriptor task)
        {
            if (!task.IsValid || task.jobType != WorkJobType.Building) return null;

            if (task.sourceInstanceId != 0
                && ConstructionJob.TryGetActive(task.sourceInstanceId, out var source))
                return source;

            if (!task.taskId.StartsWith(TaskIdPrefix, System.StringComparison.Ordinal)) return null;

            var idText = task.taskId.Substring(TaskIdPrefix.Length);
            if (!int.TryParse(idText, out var instanceId)) return null;

            return ConstructionJob.TryGetActive(instanceId, out var job) ? job : null;
        }
    }
}
