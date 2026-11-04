// JsonUtility-compatible save shape for BodyState; field names are part of the save contract.
using System;

namespace Zombera.Needs
{
    [Serializable]
    public sealed class BodySaveData
    {
        public bool hasBody;
        public float fedKcal;
        public float hydration;
        public float bodyKg;
        public float healthyKg;
        public float intakeBudgetKcal;

        public static BodyState FromSave(BodySaveData d, float healthyKgFallback, BodyTuning t)
        {
            var tuning = t ?? new BodyTuning();
            if (d == null || !d.hasBody)
            {
                return new BodyState
                {
                    HealthyKg = healthyKgFallback,
                    BodyKg = healthyKgFallback,
                    FedKcal = tuning.FedCapKcal * 0.5f,
                    Hydration = 75f,
                    IntakeBudgetKcal = tuning.MaxIntakeKcalPerDay
                };
            }

            return new BodyState
            {
                HealthyKg = d.healthyKg,
                BodyKg = d.bodyKg,
                FedKcal = d.fedKcal,
                Hydration = d.hydration,
                IntakeBudgetKcal = d.intakeBudgetKcal
            };
        }

        public BodySaveData ToSave(BodyState s)
        {
            if (s == null)
            {
                return new BodySaveData();
            }

            return new BodySaveData
            {
                hasBody = true,
                fedKcal = s.FedKcal,
                hydration = s.Hydration,
                bodyKg = s.BodyKg,
                healthyKg = s.HealthyKg,
                intakeBudgetKcal = s.IntakeBudgetKcal
            };
        }
    }
}
