// CollapseCandidateData.cs
// One candidate flattened for the pure weighted picker: no Unity object references, no behaviour, so
// CollapsePicker can run (and be tested) without touching the scene.

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Immutable snapshot of one registered collapse candidate. <see cref="Index" /> is the slot the
    ///     director assigned in its parallel candidate buffer, and <see cref="EarliestPhase" /> matches
    ///     <see cref="Zombera.Systems.OutbreakPhase" /> as an int so the picker stays Unity-free.
    /// </summary>
    public readonly struct CollapseCandidateData
    {
        public readonly int Index;
        public readonly float Weight;
        public readonly int EarliestPhase;
        public readonly bool Exempt;
        public readonly bool IsPlayer;
        public readonly bool IsSquad;
        public readonly bool AlreadyCollapsed;
        public readonly float SqrDistanceToPlayer;

        public CollapseCandidateData(
            int index,
            float weight,
            int earliestPhase,
            bool exempt,
            bool isPlayer,
            bool isSquad,
            bool alreadyCollapsed,
            float sqrDistanceToPlayer)
        {
            Index = index;
            Weight = weight;
            EarliestPhase = earliestPhase;
            Exempt = exempt;
            IsPlayer = isPlayer;
            IsSquad = isSquad;
            AlreadyCollapsed = alreadyCollapsed;
            SqrDistanceToPlayer = sqrDistanceToPlayer;
        }

        /// <summary>A copy of this candidate marked as already collapsed.</summary>
        public CollapseCandidateData AsCollapsed()
        {
            return new CollapseCandidateData(
                Index, Weight, EarliestPhase, Exempt, IsPlayer, IsSquad, true, SqrDistanceToPlayer);
        }
    }
}
