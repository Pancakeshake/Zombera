// Shared helpers for the Needs tests: shipped data, body states and the two long simulations.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    internal static class NeedsTestSupport
    {
        private const double HoursPerDay = 24d;

        public static BodyTuning Tuning()
        {
            var errors = new List<string>();
            var tuning = BodyTuning.Parse(File.ReadAllText(TestPaths.BodyJsonPath), errors);
            Assert.That(errors, Is.Empty, "body.json should parse cleanly");
            return tuning;
        }

        public static FoodTable Foods()
        {
            var errors = new List<string>();
            var table = FoodTable.Parse(File.ReadAllText(TestPaths.FoodsJsonPath), errors);
            Assert.That(errors, Is.Empty, "foods.json should parse cleanly");
            return table;
        }

        public static ButcheryTable Butchery()
        {
            var errors = new List<string>();
            var table = ButcheryTable.Parse(File.ReadAllText(TestPaths.ButcheryJsonPath), errors);
            Assert.That(errors, Is.Empty, "butchery.json should parse cleanly");
            return table;
        }

        public static BodyState State(float healthyKg, float bodyKg, float fedKcal = 2000f, float hydration = 100f, float budget = 3500f)
        {
            return new BodyState(healthyKg, bodyKg, fedKcal, hydration, budget);
        }

        public static BodyState Healthy(float healthyKg)
        {
            return State(healthyKg, healthyKg);
        }

        public static float DaysToDeath(float healthyKg, BodyActivity activity, bool topUpWater)
        {
            var tuning = Tuning();
            var state = Healthy(healthyKg);
            var drain = 0f;
            var hours = 0;
            while (drain < 1f && hours < 200000)
            {
                if (topUpWater)
                {
                    state.Hydration = 100f;
                }

                drain += BodyModel.Advance(state, 1.0, activity, RationPolicy.Normal, tuning).HealthDrainFraction;
                hours++;
            }

            return (float)(hours / HoursPerDay);
        }

        public static float DaysToThirstDeath(BodyActivity activity)
        {
            var tuning = Tuning();
            var state = Healthy(75f);
            var drain = 0f;
            var hours = 0;
            while (drain < 1f && hours < 200000)
            {
                state.FedKcal = tuning.FedCapKcal;
                drain += BodyModel.Advance(state, 1.0, activity, RationPolicy.Normal, tuning).HealthDrainFraction;
                hours++;
            }

            return (float)(hours / HoursPerDay);
        }

        public static BodyState Feed(BodyState state, RationPolicy ration, float days, float mealKcal)
        {
            var tuning = Tuning();
            var food = new FoodValue("meal", mealKcal, 0f, false);
            var hours = (int)Math.Round(days * HoursPerDay);
            for (var hour = 0; hour < hours; hour++)
            {
                state.Hydration = 100f;
                BodyModel.Advance(state, 1.0, BodyActivity.Average, ration, tuning);
                while (AutoEatRules.WantsFood(state, ration, tuning))
                {
                    var before = state.FedKcal;
                    BodyModel.Eat(state, in food, tuning);
                    if (state.FedKcal <= before)
                    {
                        break;
                    }
                }
            }

            return state;
        }

        public static float DaysToReachWeight(BodyState state, RationPolicy ration, float targetKg, float mealKcal, int maxDays)
        {
            var tuning = Tuning();
            var food = new FoodValue("meal", mealKcal, 0f, false);
            var hours = maxDays * 24;
            for (var hour = 0; hour < hours; hour++)
            {
                state.Hydration = 100f;
                BodyModel.Advance(state, 1.0, BodyActivity.Average, ration, tuning);
                while (AutoEatRules.WantsFood(state, ration, tuning))
                {
                    var before = state.FedKcal;
                    BodyModel.Eat(state, in food, tuning);
                    if (state.FedKcal <= before)
                    {
                        break;
                    }
                }

                if (state.BodyKg >= targetKg)
                {
                    return (float)((hour + 1) / HoursPerDay);
                }
            }

            return -1f;
        }
    }
}
