// Pure construction state machine (PLAN §6.1-§6.3): Ghost -> Site -> Building -> Complete.
using System;

namespace Zombera.Building
{
    /// <summary>Outcome of one <see cref="ConstructionSite.AddWork"/> call.</summary>
    public enum WorkTickResult
    {
        /// <summary>The site has not been reserved yet (still a ghost).</summary>
        NotStarted = 0,

        /// <summary>The caller cancelled the job; no further work is accepted.</summary>
        Cancelled = 1,

        /// <summary>The first-tick material take was refused; the job stays posted.</summary>
        Blocked = 2,

        /// <summary>A zero-length tick changed nothing.</summary>
        NoWork = 3,

        /// <summary>Work was applied and progress is still below 1.</summary>
        Progressed = 4,

        /// <summary>This tick reached progress 1.</summary>
        Completed = 5,

        /// <summary>The job was already finished.</summary>
        AlreadyComplete = 6
    }

    /// <summary>
    /// One build/upgrade/deconstruct/repair job on one structure. Materials are only reserved when
    /// the ghost becomes a site; the first work tick calls the all-or-nothing port exactly once.
    /// Interrupting keeps both progress and the consumed flag so a new worker can resume.
    /// </summary>
    public sealed class ConstructionSite
    {
        private readonly IConstructionMaterialPort _materialPort;
        private readonly float _repairHp;

        public StructureId OwnerId { get; private set; }

        /// <summary>Alias for <see cref="OwnerId"/>; the job and the record share this id.</summary>
        public StructureId StructureId => OwnerId;

        public BuildPieceDef Def { get; }

        public ConstructionJobType JobType { get; }

        /// <summary>Current tier (for an upgrade this is the tier being upgraded from).</summary>
        public int Tier { get; }

        /// <summary>Upgrade target tier, otherwise equal to <see cref="Tier"/>.</summary>
        public int TargetTier { get; }

        /// <summary>Total work for this job in game-minutes at skill 0.</summary>
        public float WorkAmount { get; }

        public StructureState State { get; private set; }

        public float Progress { get; private set; }

        /// <summary>True once the first work tick consumed the reserved materials.</summary>
        public bool Consumed { get; private set; }

        public bool IsInterrupted { get; private set; }

        public bool IsCancelled { get; private set; }

        public ItemCost[] ReservedMaterials { get; private set; }

        public ConstructionSite(StructureId structureId, BuildPieceDef def, int tier, IConstructionMaterialPort materialPort)
            : this(structureId, def, ConstructionJobType.Build, tier, tier, 0f, materialPort)
        {
        }

        public ConstructionSite(StructureId structureId, BuildPieceDef def, int tier, Func<ItemCost[], bool> tryConsume)
            : this(structureId, def, tier, new DelegateMaterialPort(tryConsume))
        {
        }

        public ConstructionSite(
            StructureId structureId,
            BuildPieceDef def,
            ConstructionJobType jobType,
            int currentTier,
            int targetTier,
            float currentHp,
            IConstructionMaterialPort materialPort)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            if (materialPort == null)
            {
                throw new ArgumentNullException(nameof(materialPort));
            }

            if (!def.SupportsTier(currentTier))
            {
                throw new ArgumentOutOfRangeException(nameof(currentTier), currentTier, "Piece '" + def.Id + "' does not support this tier.");
            }

            if (jobType == ConstructionJobType.Upgrade && !def.SupportsTier(targetTier))
            {
                throw new ArgumentOutOfRangeException(nameof(targetTier), targetTier, "Piece '" + def.Id + "' does not support the target tier.");
            }

            if (jobType == ConstructionJobType.Upgrade && targetTier <= currentTier)
            {
                throw new ArgumentOutOfRangeException(nameof(targetTier), targetTier, "Upgrade target must be above the current tier.");
            }

            OwnerId = structureId;
            Def = def;
            JobType = jobType;
            Tier = currentTier;
            TargetTier = jobType == ConstructionJobType.Upgrade ? targetTier : currentTier;
            _repairHp = currentHp > 0f ? currentHp : 0f;
            _materialPort = materialPort;
            WorkAmount = ConstructionJobRules.WorkAmount(jobType, def, currentTier, TargetTier, _repairHp);
            State = StructureState.Ghost;
            ReservedMaterials = Array.Empty<ItemCost>();
        }

        /// <summary>
        /// Ghost -> Site. The cost is reserved (nothing consumed); returns false for any other state.
        /// </summary>
        public bool TryBeginSite()
        {
            if (IsCancelled || State != StructureState.Ghost)
            {
                return false;
            }

            ReservedMaterials = ConstructionJobRules.ReservedMaterials(JobType, Def, Tier, TargetTier, _repairHp);
            State = StructureState.Site;
            Progress = 0f;
            Consumed = false;
            return true;
        }

        /// <summary>Applies a work tick against the job's total work amount.</summary>
        public WorkTickResult AddWork(float dtWorkGameMinutes, float workAmount)
        {
            if (float.IsNaN(workAmount) || workAmount <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(workAmount), workAmount, "Work amount must be positive.");
            }

            if (float.IsNaN(dtWorkGameMinutes) || dtWorkGameMinutes < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(dtWorkGameMinutes), dtWorkGameMinutes, "Work time must be non-negative.");
            }

            if (dtWorkGameMinutes == 0f)
            {
                return WorkTickResult.NoWork;
            }

            if (IsCancelled)
            {
                return WorkTickResult.Cancelled;
            }

            if (State == StructureState.Ghost)
            {
                return WorkTickResult.NotStarted;
            }

            if (State == StructureState.Complete || State == StructureState.Broken)
            {
                return WorkTickResult.AlreadyComplete;
            }

            if (!Consumed)
            {
                if (!_materialPort.TryConsume(ReservedMaterials))
                {
                    return WorkTickResult.Blocked;
                }

                Consumed = true;
            }

            State = StructureState.Building;
            IsInterrupted = false;
            Progress = MathF.Min(1f, Progress + (dtWorkGameMinutes / workAmount));
            if (Progress < 1f)
            {
                return WorkTickResult.Progressed;
            }

            State = StructureState.Complete;
            return WorkTickResult.Completed;
        }

        /// <summary>Applies a work tick using the job's stored work amount.</summary>
        public WorkTickResult AddWork(float dtWorkGameMinutes) => AddWork(dtWorkGameMinutes, WorkAmount);

        /// <summary>
        /// Restores the persisted progress and consumed flag of a resumed job (PLAN §6.2, §8.2).
        /// A ghost is first turned into a site so the reserved list matches the saved record; the
        /// consumed flag is taken from the record so a resumed tick never charges the cost twice.
        /// </summary>
        public bool TryRestoreProgress(float progress01, bool consumed)
        {
            if (IsCancelled || float.IsNaN(progress01))
            {
                return false;
            }

            if (State == StructureState.Ghost && !TryBeginSite())
            {
                return false;
            }

            if (State == StructureState.Complete || State == StructureState.Broken)
            {
                return false;
            }

            var clamped = progress01 < 0f ? 0f : (progress01 > 1f ? 1f : progress01);
            Progress = clamped;
            Consumed = consumed;
            State = clamped > 0f ? StructureState.Building : StructureState.Site;
            IsInterrupted = false;
            return true;
        }

        /// <summary>Keeps progress and the consumed flag; a later worker resumes from here.</summary>
        public bool Interrupt()
        {
            if (IsCancelled || State == StructureState.Ghost || State == StructureState.Complete)
            {
                return false;
            }

            IsInterrupted = true;
            return true;
        }

        /// <summary>
        /// Cancels a site or building job and returns the §4.5 refund: 100% below 10% progress,
        /// otherwise 50% rounded down per material. Nothing is refunded for an unreserved ghost.
        /// </summary>
        public ItemCost[] Cancel()
        {
            if (IsCancelled)
            {
                return Array.Empty<ItemCost>();
            }

            if (State == StructureState.Complete)
            {
                throw new InvalidOperationException("A completed job cannot be cancelled; deconstruct it instead.");
            }

            if (State == StructureState.Ghost)
            {
                IsCancelled = true;
                return Array.Empty<ItemCost>();
            }

            var refund = CancelRefund.Compute(ReservedMaterials, Progress);
            IsCancelled = true;
            return refund;
        }

        /// <summary>50% of the current tier's cost, rounded down per material (PLAN §4.5).</summary>
        public ItemCost[] ComputeDeconstructRefund() => Zombera.Building.DeconstructRefund.Compute(Def, Tier);

        private sealed class DelegateMaterialPort : IConstructionMaterialPort
        {
            private readonly Func<ItemCost[], bool> _tryConsume;

            internal DelegateMaterialPort(Func<ItemCost[], bool> tryConsume)
            {
                _tryConsume = tryConsume ?? throw new ArgumentNullException(nameof(tryConsume));
            }

            public bool TryConsume(ItemCost[] cost) => _tryConsume(cost);
        }
    }
}
