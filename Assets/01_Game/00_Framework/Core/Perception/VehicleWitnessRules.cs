// Pure vehicle-witness rules: which entry into a vehicle is a reported theft, and the window that folds a
// run-over kill and its UnitDeathEvent into one Murder.
namespace Zombera.Perception
{
    public static class VehicleWitnessRules
    {
        /// <summary>A run-over kill and its UnitDeathEvent are one Murder, whichever arrives first.</summary>
        public const float KillDeathDedupeSeconds = 3f;

        /// <summary>
        ///     Classifies a vehicle entry: only a driven vehicle that was not the driver's own is a theft, and a
        ///     police/armed-response vehicle is the more severe kind. False leaves <paramref name="kind" /> on
        ///     <see cref="WitnessKind.Theft" /> (the ignored value).
        /// </summary>
        public static bool TryTheftKind(bool hasDriver, bool stolen, bool isPoliceVehicle, out WitnessKind kind)
        {
            kind = WitnessKind.Theft;
            if (!hasDriver || !stolen) return false;

            kind = isPoliceVehicle ? WitnessKind.PoliceVehicleTheft : WitnessKind.VehicleTheft;
            return true;
        }
    }
}
