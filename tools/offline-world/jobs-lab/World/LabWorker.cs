// LabWorker.cs — the lab's IJobWorker: a 3.5 m/s dot with a profile, a skill table and a work-point flag.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal sealed class LabWorker : IJobWorker
    {
        private JobVec2 _position;

        public LabWorker(long workerId, string name, string saveKey, JobVec2 position)
        {
            WorkerId = workerId;
            Name = name;
            SaveKey = saveKey;
            _position = position;
        }

        public long WorkerId { get; }

        public string Name { get; }

        public string SaveKey { get; }

        public bool IsPlayerLeader { get; set; }

        public bool Eligible { get; set; } = true;

        public bool AtWorkPoint { get; set; }

        public bool Sleeping { get; set; }

        // A fatigue-stopped member outside a Sleep slot rests where it stands, at the ground rate (no bed).
        public bool RestingOnGround { get; set; }

        // A step can pin sleep on (scenario 07's clock jump); otherwise the schedule decides.
        public bool SleepForced { get; set; }

        public bool InBed { get; set; }

        public bool HeldForCombat { get; set; }

        public bool AllColumns { get; set; } = true;

        public HashSet<string> Columns { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int> Skills { get; } = new(StringComparer.Ordinal);

        public float MoveSpeed { get; set; } = LabTravelCost.WalkSpeed;

        public JobVec2 Position => _position;

        public bool EligibleNow => Eligible;

        public bool IsHeldForCombat => HeldForCombat;

        public bool IsAtWorkPoint => AtWorkPoint;

        public bool IsSleeping => Sleeping;

        public bool IsInBed => InBed;

        public float BodyWorkMultiplier => 1f;

        public int LevelOf(string skillKey) =>
            !string.IsNullOrEmpty(skillKey) && Skills.TryGetValue(skillKey, out var level) ? level : 0;

        public bool CanUseColumn(string columnId) => AllColumns || Columns.Contains(columnId);

        public void SetPosition(float x, float z) => _position = new JobVec2(x, z);

        public bool MoveToward(JobVec2 target, float stepMeters)
        {
            var dx = target.X - _position.X;
            var dz = target.Z - _position.Z;
            var distance = MathF.Sqrt((dx * dx) + (dz * dz));
            if (distance <= stepMeters || distance < 1e-4f)
            {
                _position = target;
                return true;
            }

            var scale = stepMeters / distance;
            _position = new JobVec2(_position.X + (dx * scale), _position.Z + (dz * scale));
            return false;
        }
    }
}
