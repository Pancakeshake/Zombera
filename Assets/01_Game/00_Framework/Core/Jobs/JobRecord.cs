// One live job slot: spec, state, progress, fixed claim array and the no-progress block timer.
namespace Zombera.Jobs
{
    internal struct ClaimSlot
    {
        public bool Occupied;
        public long WorkerId;
        public JobVec2 WorkPoint;
        public float Radius;
        public bool ForceAssigned;
    }

    internal sealed class JobRecord
    {
        public const int MaxClaims = 8;

        public JobId Id;
        public JobSpec Spec;
        public JobState State;
        public float Progress01;
        public float HoursWithoutProgress;
        public bool AwaitingOwner;
        public bool ProgressedThisTick;
        public bool PausedThisTick;
        public readonly ClaimSlot[] Claims = new ClaimSlot[MaxClaims];

        public int WorkerLimit
        {
            get
            {
                if (Spec.MaxWorkers < 1)
                {
                    return 1;
                }

                return Spec.MaxWorkers > MaxClaims ? MaxClaims : Spec.MaxWorkers;
            }
        }

        public bool HasClaims
        {
            get
            {
                for (var i = 0; i < Claims.Length; i++)
                {
                    if (Claims[i].Occupied)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public JobView View() => new JobView(
            Id,
            State,
            Progress01,
            Spec.Position,
            Spec.Radius,
            Spec.TypeId,
            Spec.WorkAmount,
            (OwnerKind)Spec.OwnerKind,
            OwnerKey.IdOf(JobBoard.OwnerKeyOf(in Spec)),
            Spec.StationId,
            Spec.RequiredItems);

        public bool HasClaimBy(long workerId)
        {
            for (var i = 0; i < Claims.Length; i++)
            {
                if (Claims[i].Occupied && Claims[i].WorkerId == workerId)
                {
                    return true;
                }
            }

            return false;
        }

        public int IndexOfClaim(long workerId)
        {
            for (var i = 0; i < Claims.Length; i++)
            {
                if (Claims[i].Occupied && Claims[i].WorkerId == workerId)
                {
                    return i;
                }
            }

            return -1;
        }

        public int FirstFreeClaim()
        {
            var limit = WorkerLimit;
            for (var i = 0; i < limit; i++)
            {
                if (!Claims[i].Occupied)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
