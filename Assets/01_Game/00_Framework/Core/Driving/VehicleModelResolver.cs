// Resolve vehicle model names (root or LOD0 child) to tuning presets and bike/police flags.
using System;

namespace Zombera.Driving
{
    /// <summary>
    ///     Name-based vehicle classification for prefabs and their LOD0 children. Calls are one-per-car, so the
    ///     returned tuning allocation is deliberate; the flag queries allocate nothing.
    /// </summary>
    public static class VehicleModelResolver
    {
        /// <summary>Case-insensitive contains: police/interceptor, then jeep, then ute/truck, else sedan.</summary>
        public static VehicleTuning ResolveTuning(string modelName)
        {
            if (Contains(modelName, "interceptor") || Contains(modelName, "police"))
            {
                return VehicleTuning.Interceptor();
            }

            if (Contains(modelName, "jeep"))
            {
                return VehicleTuning.Jeep();
            }

            if (Contains(modelName, "ute") || Contains(modelName, "truck"))
            {
                return VehicleTuning.Ute();
            }

            return VehicleTuning.Sedan();
        }

        /// <summary>True for the Harley and other two-wheeled model names ("harley"/"bike"/"motorcycle").</summary>
        public static bool IsBike(string modelName)
        {
            return Contains(modelName, "harley")
                || Contains(modelName, "bike")
                || Contains(modelName, "motorcycle");
        }

        /// <summary>True for "interceptor"/"police"; maps to the heavier police-vehicle theft weight.</summary>
        public static bool IsPolice(string modelName)
        {
            return Contains(modelName, "interceptor") || Contains(modelName, "police");
        }

        private static bool Contains(string modelName, string token)
        {
            return !string.IsNullOrEmpty(modelName)
                && modelName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
