// Scope: one provider's answer for a hover hit or a proximity scan. StableKey + TargetIndex survive pooling.
using UnityEngine;

namespace Zombera.Interaction
{
    public struct InteractionCandidate
    {
        public IInteractionTargetProvider Provider;
        public Object Target;
        public int TargetIndex;

        /// <summary>Provider-defined identity that stays equal across frames while the target is the same one.</summary>
        public long StableKey;

        public Vector3 Position;
        public Vector3 ApproachPoint;
        public float Distance;
        public float FacingAngle;
        public bool OutOfReach;
        public bool ForceWin;
    }
}
