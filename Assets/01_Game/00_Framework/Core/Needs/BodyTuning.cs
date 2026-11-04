// Body numbers and their JSON file: every tuning value lives here, with the shipped file matching these defaults.
using System;
using System.Collections.Generic;
using Zombera.Social;

namespace Zombera.Needs
{
    public enum BodyActivity
    {
        Rest = 0,
        Average = 1,
        Work = 2
    }

    public enum RationPolicy
    {
        Half = 0,
        Normal = 1,
        Plenty = 2
    }

    public sealed class BodyTuning
    {
        public float RestBurnKcalPerDay = 1700f;
        public float AverageBurnKcalPerDay = 2000f;
        public float WorkBurnKcalPerDay = 2800f;
        public float FedCapKcal = 2500f;
        public float EmptyBufferBurnMultiplier = 0.85f;
        public float LossKcalPerKg = 3750f;
        public float RegainBelowHealthyKcalPerKg = 3750f;
        public float GainAboveHealthyKcalPerKg = 7700f;
        public float MaxIntakeKcalPerDay = 3500f;
        public float DeathThresholdFraction = 0.60f;
        public float StarvationDrainGameHours = 12f;
        public float ThirstDrainGameHours = 6f;
        public float RestHydrationPerDay = 20f;
        public float AverageHydrationPerDay = 25f;
        public float WorkHydrationPerDay = 35f;
        public float HydrationPointsPerLitre = 10f;
        public float AutoEatStartKcal = 800f;
        public float AutoEatStopKcal = 2000f;
        public float AutoDrinkHydration = 50f;
        public float PlentyStopKcal = 2500f;
        public float HalfRationIntakeKcalPerDay = 1000f;

        public static BodyTuning Parse(string json, List<string> errors)
        {
            var tuning = new BodyTuning();
            var errorList = errors ?? new List<string>();

            SocialJsonValue root;
            string parseError;
            if (!SocialJson.TryParse(json, out root, out parseError))
            {
                errorList.Add("body: " + parseError);
                return tuning;
            }

            if (root == null || root.Kind != SocialJsonKind.Object)
            {
                errorList.Add("body: root must be an object");
                return tuning;
            }

            tuning.RestBurnKcalPerDay = ReadNumber(root, "restBurnKcalPerDay", tuning.RestBurnKcalPerDay, errorList);
            tuning.AverageBurnKcalPerDay = ReadNumber(root, "averageBurnKcalPerDay", tuning.AverageBurnKcalPerDay, errorList);
            tuning.WorkBurnKcalPerDay = ReadNumber(root, "workBurnKcalPerDay", tuning.WorkBurnKcalPerDay, errorList);
            tuning.FedCapKcal = ReadNumber(root, "fedCapKcal", tuning.FedCapKcal, errorList);
            tuning.EmptyBufferBurnMultiplier = ReadNumber(root, "emptyBufferBurnMultiplier", tuning.EmptyBufferBurnMultiplier, errorList);
            tuning.LossKcalPerKg = ReadNumber(root, "lossKcalPerKg", tuning.LossKcalPerKg, errorList);
            tuning.RegainBelowHealthyKcalPerKg = ReadNumber(root, "regainBelowHealthyKcalPerKg", tuning.RegainBelowHealthyKcalPerKg, errorList);
            tuning.GainAboveHealthyKcalPerKg = ReadNumber(root, "gainAboveHealthyKcalPerKg", tuning.GainAboveHealthyKcalPerKg, errorList);
            tuning.MaxIntakeKcalPerDay = ReadNumber(root, "maxIntakeKcalPerDay", tuning.MaxIntakeKcalPerDay, errorList);
            tuning.DeathThresholdFraction = ReadNumber(root, "deathThresholdFraction", tuning.DeathThresholdFraction, errorList);
            tuning.StarvationDrainGameHours = ReadNumber(root, "starvationDrainGameHours", tuning.StarvationDrainGameHours, errorList);
            tuning.ThirstDrainGameHours = ReadNumber(root, "thirstDrainGameHours", tuning.ThirstDrainGameHours, errorList);
            tuning.RestHydrationPerDay = ReadNumber(root, "restHydrationPerDay", tuning.RestHydrationPerDay, errorList);
            tuning.AverageHydrationPerDay = ReadNumber(root, "averageHydrationPerDay", tuning.AverageHydrationPerDay, errorList);
            tuning.WorkHydrationPerDay = ReadNumber(root, "workHydrationPerDay", tuning.WorkHydrationPerDay, errorList);
            tuning.HydrationPointsPerLitre = ReadNumber(root, "hydrationPointsPerLitre", tuning.HydrationPointsPerLitre, errorList);
            tuning.AutoEatStartKcal = ReadNumber(root, "autoEatStartKcal", tuning.AutoEatStartKcal, errorList);
            tuning.AutoEatStopKcal = ReadNumber(root, "autoEatStopKcal", tuning.AutoEatStopKcal, errorList);
            tuning.AutoDrinkHydration = ReadNumber(root, "autoDrinkHydration", tuning.AutoDrinkHydration, errorList);
            tuning.PlentyStopKcal = ReadNumber(root, "plentyStopKcal", tuning.PlentyStopKcal, errorList);
            tuning.HalfRationIntakeKcalPerDay = ReadNumber(root, "halfRationIntakeKcalPerDay", tuning.HalfRationIntakeKcalPerDay, errorList);
            return tuning;
        }

        private static float ReadNumber(SocialJsonValue root, string key, float fallback, List<string> errors)
        {
            var node = root.Get(key);
            if (node == null)
            {
                return fallback;
            }

            if (node.Kind != SocialJsonKind.Number)
            {
                errors.Add("body." + key + ": must be a number");
                return fallback;
            }

            var value = node.AsFloat(fallback);
            if (value <= 0f)
            {
                errors.Add("body." + key + ": must be positive");
                return fallback;
            }

            return value;
        }
    }
}
