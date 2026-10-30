// Small read-only views the host supplies to the pure wanted core.
namespace Zombera.Wanted
{
    public struct ObserverView
    {
        public bool Alive;
        public bool Incapacitated;
        public float X;
        public float Z;
    }

    public struct PerpetratorView
    {
        public bool Exists;
        public float X;
        public float Z;
        public int HouseId;
        public bool InsideClosedHouse;
    }

    public struct PoliceAwareness
    {
        public bool AnyAlerted;
        public bool HasLastKnown;
        public float LastKnownX;
        public float LastKnownZ;
    }

    public struct CityContext
    {
        public float Collapse01;
        public int LivingOfficers;
        public bool HasStation;
        public float StationX;
        public float StationZ;
    }
}
