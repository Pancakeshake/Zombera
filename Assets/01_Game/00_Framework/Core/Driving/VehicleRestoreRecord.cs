// Unity-free saved-car record shared by the restore planner, its tests and the World host.
using System;

namespace Zombera.Driving
{
    /// <summary>The two persisted car origins. Stored as a string so a save stays JsonUtility-stable.</summary>
    public static class VehicleRestoreKinds
    {
        public const string Parked = "Parked";
        public const string Traffic = "Traffic";
    }

    /// <summary>
    ///     One car as it was saved: a parked world instance or a traffic instance the player took. The planner
    ///     never sees Unity types, so this is the only shape that crosses into Core.
    /// </summary>
    public sealed class VehicleRestoreRecord
    {
        public int WorldSeed;
        public string Kind = VehicleRestoreKinds.Parked;
        public string SourceName = string.Empty;
        public string ModelKey = string.Empty;
        public float HomeX;
        public float HomeZ;
        public float X;
        public float Y;
        public float Z;
        public float Yaw;
        public float Health;
        public int ArmourLevel;
        public bool WasSeated;

        public bool IsParked => string.Equals(Kind, VehicleRestoreKinds.Parked, StringComparison.Ordinal);

        /// <summary>Value copy used when a payload is handed back to a later load.</summary>
        public VehicleRestoreRecord Clone() => (VehicleRestoreRecord)MemberwiseClone();
    }
}
