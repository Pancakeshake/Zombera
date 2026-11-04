// Energy, weight and hydration simulation: one pure step, a splitter for long jumps, and eating.
using System;

namespace Zombera.Needs
{
    public struct BodyStepResult
    {
        public float HealthDrainFraction;
    }

    public static class BodyModel
    {
        public const float HydrationMax = 100f;

        public static BodyStepResult Advance(BodyState s, double hours, BodyActivity activity, RationPolicy ration, BodyTuning t)
        {
            var result = default(BodyStepResult);
            if (s == null || t == null || hours <= 0.0)
            {
                return result;
            }

            BurnStep(s, hours, activity, t);
            GainStep(s, hours, ration, t);
            HydrationStep(s, hours, activity, t);
            BudgetStep(s, hours, ration, t);
            AddDrain(s, hours, t, ref result);
            return result;
        }

        public static float AdvanceMany(BodyState s, double hours, BodyActivity activity, RationPolicy ration, BodyTuning t)
        {
            if (s == null || t == null || hours <= 0.0)
            {
                return 0f;
            }

            var total = 0f;
            var remaining = hours;
            while (remaining > 0.0)
            {
                var step = remaining > 1.0 ? 1.0 : remaining;
                total += Advance(s, step, activity, ration, t).HealthDrainFraction;
                remaining -= step;
            }

            return total;
        }

        public static void Eat(BodyState s, in FoodValue food, BodyTuning t)
        {
            if (s == null || t == null)
            {
                return;
            }

            AddCalories(s, food.Kcal, t);
            AddWater(s, food.WaterL, t);
        }

        public static float PercentOfHealthy(BodyState s)
        {
            if (s == null || s.HealthyKg <= 0f)
            {
                return 0f;
            }

            return s.BodyKg / s.HealthyKg * 100f;
        }

        private static void BurnStep(BodyState s, double hours, BodyActivity activity, BodyTuning t)
        {
            var burn = BurnPerDay(activity, t) / 24.0 * hours;
            var fed = s.FedKcal < 0f ? 0.0 : s.FedKcal;
            var covered = Math.Min(fed, burn);
            var uncovered = burn - covered;
            s.FedKcal = (float)Math.Max(0.0, fed - covered);
            if (uncovered <= 0.0)
            {
                return;
            }

            var lostKg = uncovered * t.EmptyBufferBurnMultiplier / t.LossKcalPerKg;
            s.BodyKg = (float)(s.BodyKg - lostKg);
        }

        private static void GainStep(BodyState s, double hours, RationPolicy ration, BodyTuning t)
        {
            var stop = GainStopKcal(s, ration, t);
            var fed = s.FedKcal < 0f ? 0.0 : s.FedKcal;
            if (fed <= stop)
            {
                return;
            }

            var convert = Math.Min(fed - stop, t.MaxIntakeKcalPerDay / 24.0 * hours);
            if (convert <= 0.0)
            {
                return;
            }

            var kcalPerKg = s.BodyKg < s.HealthyKg ? t.RegainBelowHealthyKcalPerKg : t.GainAboveHealthyKcalPerKg;
            s.BodyKg = (float)(s.BodyKg + convert / kcalPerKg);
            s.FedKcal = (float)(fed - convert);
        }

        private static void HydrationStep(BodyState s, double hours, BodyActivity activity, BodyTuning t)
        {
            var hydration = s.Hydration - HydrationPerDay(activity, t) / 24.0 * hours;
            s.Hydration = hydration < 0.0 ? 0f : (float)hydration;
        }

        private static void BudgetStep(BodyState s, double hours, RationPolicy ration, BodyTuning t)
        {
            var limit = IntakeLimit(ration, t);
            var budget = s.IntakeBudgetKcal < 0f ? 0.0 : s.IntakeBudgetKcal;
            budget += limit / 24.0 * hours;
            s.IntakeBudgetKcal = budget > limit ? limit : (float)budget;
        }

        private static void AddDrain(BodyState s, double hours, BodyTuning t, ref BodyStepResult result)
        {
            var deathKg = t.DeathThresholdFraction * s.HealthyKg;
            if (s.FedKcal <= 0f && s.BodyKg <= deathKg)
            {
                result.HealthDrainFraction += (float)(hours / t.StarvationDrainGameHours);
            }

            if (s.Hydration <= 0f)
            {
                result.HealthDrainFraction += (float)(hours / t.ThirstDrainGameHours);
            }
        }

        private static void AddCalories(BodyState s, float kcal, BodyTuning t)
        {
            if (kcal <= 0f)
            {
                return;
            }

            var budget = s.IntakeBudgetKcal < 0f ? 0f : s.IntakeBudgetKcal;
            var room = t.FedCapKcal - s.FedKcal;
            if (room < 0f)
            {
                room = 0f;
            }

            var add = Math.Min(kcal, Math.Min(budget, room));
            if (add <= 0f)
            {
                return;
            }

            s.FedKcal += add;
            s.IntakeBudgetKcal = budget - add;
        }

        private static void AddWater(BodyState s, float litres, BodyTuning t)
        {
            if (litres <= 0f)
            {
                return;
            }

            var hydration = s.Hydration + litres * t.HydrationPointsPerLitre;
            s.Hydration = hydration > HydrationMax ? HydrationMax : hydration;
        }

        private static float GainStopKcal(BodyState s, RationPolicy ration, BodyTuning t)
        {
            var stop = ration == RationPolicy.Plenty || s.BodyKg < s.HealthyKg
                ? t.PlentyStopKcal
                : t.AutoEatStopKcal;
            // A threshold at or above the fed cap leaves no surplus to convert; the shipped
            // Plenty/underweight threshold equals the cap, so use the normal stop in that case.
            return stop < t.FedCapKcal ? stop : t.AutoEatStopKcal;
        }

        private static float BurnPerDay(BodyActivity activity, BodyTuning t)
        {
            switch (activity)
            {
                case BodyActivity.Rest:
                    return t.RestBurnKcalPerDay;
                case BodyActivity.Work:
                    return t.WorkBurnKcalPerDay;
                default:
                    return t.AverageBurnKcalPerDay;
            }
        }

        private static float HydrationPerDay(BodyActivity activity, BodyTuning t)
        {
            switch (activity)
            {
                case BodyActivity.Rest:
                    return t.RestHydrationPerDay;
                case BodyActivity.Work:
                    return t.WorkHydrationPerDay;
                default:
                    return t.AverageHydrationPerDay;
            }
        }

        private static float IntakeLimit(RationPolicy ration, BodyTuning t)
        {
            return ration == RationPolicy.Half ? t.HalfRationIntakeKcalPerDay : t.MaxIntakeKcalPerDay;
        }
    }
}
