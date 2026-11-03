// Result of one resolved hit.
namespace Zombera.Health
{
    public struct HitOutcome
    {
        public BodyPart Part;
        public float WoundDealt;
        public float StunDealt;
        public float BleedAdded;
        public bool Ignored;
        public bool CritRolled;
        public bool WasCrit;
        public bool KnockedOut;
        public KnockoutCause KnockoutCause;
        public bool Died;
        public DeathCause DeathCause;
        public int NewlyCrippledMask;
    }
}
