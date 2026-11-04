// Mutable body state for one character: healthy weight, current weight, fed buffer, hydration and today's intake budget.
namespace Zombera.Needs
{
    public sealed class BodyState
    {
        public float HealthyKg;
        public float BodyKg;
        public float FedKcal;
        public float Hydration;
        public float IntakeBudgetKcal;

        public BodyState()
        {
        }

        public BodyState(float healthyKg, float bodyKg, float fedKcal, float hydration, float intakeBudgetKcal)
        {
            HealthyKg = healthyKg;
            BodyKg = bodyKg;
            FedKcal = fedKcal;
            Hydration = hydration;
            IntakeBudgetKcal = intakeBudgetKcal;
        }
    }
}
