using Zombera.Characters;

namespace Zombera.Inventory
{
    public static class ContainerSearchTuning
    {
        private const float UntrainedFactor = 1.35f;
        private const float MasteredFactor = 0.55f;

        /// <summary>1.35x at Scavenging 1, 0.55x at 100, eased by the shared skill curve.</summary>
        public static float ScavengingFactor(int scavenging)
        {
            var eased = SkillProgressionCurve.Eased(scavenging);
            return UntrainedFactor - ((UntrainedFactor - MasteredFactor) * eased);
        }

        public static float NoiseIntervalSeconds { get { return 1f; } }
    }
}
