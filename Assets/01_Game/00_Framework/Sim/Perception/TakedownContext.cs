// Inputs of one assassination / knockout attempt.
namespace Zombera.Perception
{
    public struct TakedownContext
    {
        public int TakedownLevel;
        public int TargetPerceptionLevel;
        public AwarenessState TargetAwareness;
        public TakedownTargetType TargetType;
        public TakedownMode Mode;
        public TakedownWeaponClass Weapon;
        public PerceptionPosture AttackerPosture;
        public PVec2 AttackerPos;
        public PVec2 TargetPos;
        public float TargetFacingYaw;
        public float WeaponReach;
        public bool TargetDowned;
        public bool TargetHostile;
        public float Light01;
    }
}
