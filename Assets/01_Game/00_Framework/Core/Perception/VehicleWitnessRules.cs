// Pure vehicle-witness rules: which entry into a vehicle is a reported theft, what a civilian run-over is, and
// the window that folds a run-over kill and its UnitDeathEvent into one Murder.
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

        /// <summary>
        ///     Classifies a run-over of a street civilian (no Unit, never hostile, never a zombie): a kill is a
        ///     Murder, anything less an Assault. A driverless car or a zombie at the wheel commits no crime; false
        ///     leaves <paramref name="kind" /> on <see cref="WitnessKind.Assault" /> (the ignored value).
        /// </summary>
        public static bool TryCivilianRunOverKind(bool hasDriver, bool driverIsZombie, bool killed, out WitnessKind kind)
        {
            kind = WitnessKind.Assault;
            if (!hasDriver || driverIsZombie) return false;

            if (killed) kind = WitnessKind.Murder;
            return true;
        }
    }
}
