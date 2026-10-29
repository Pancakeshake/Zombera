// Result of one thieving attempt: success, detection, crime flag, chances, noise, shout and XP.
namespace Zombera.Perception
{
    public struct TheftOutcome
    {
        public bool Success;
        public bool Detected;
        public bool IsCrime;
        public bool VictimAlerted;
        public float SuccessChance;
        public float DetectChance;
        public float NoiseRadius;
        public float ShoutRadius;
        public float ThievingXp;
    }
}
