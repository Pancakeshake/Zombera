// Result of one resolved takedown: noise, shout, act window, XP, alert and standing change.
namespace Zombera.Perception
{
    public struct TakedownOutcome
    {
        public bool Allowed;
        public bool Success;
        public TakedownMode Mode;
        public float NoiseRadius;
        public float ShoutRadius;
        public float ActWindowSeconds;
        public float Xp;
        public bool TargetAlerted;
        public int StandingDelta;
    }
}
