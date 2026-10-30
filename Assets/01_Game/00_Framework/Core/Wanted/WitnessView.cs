// One witness record as the host adapter supplies it; positions are world X/Z.
namespace Zombera.Wanted
{
    public struct WitnessView
    {
        public uint Sequence;
        public long ObserverKey;
        public long TargetKey;
        public long VictimKey;
        public uint ActId;
        public CrimeKind Crime;
        public float TimeSeconds;
        public float X;
        public float Z;
        public bool ObserverIsPolice;
        public int ObserverSeed;
    }
}
