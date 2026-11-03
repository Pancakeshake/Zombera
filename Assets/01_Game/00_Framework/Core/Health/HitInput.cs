// Input to one resolved hit.
namespace Zombera.Health
{
    public struct HitInput
    {
        public float Damage;
        public WoundKind Kind;
        public float BleedMultiplier;
        public BodyPart Part;
        public HitStyle Style;
        public float AttackerSkill01;
        public CombatIntent Intent;
        public bool ForceCrit;
    }
}
