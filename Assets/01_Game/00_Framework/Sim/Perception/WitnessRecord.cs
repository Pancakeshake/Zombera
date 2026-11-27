// One witnessed crime: observer/target/victim keys, kind, time, spot and a monotonic sequence id.
//
// KEY SEMANTICS (read this before consuming the ledger):
//   ObserverKey = WHO SAW IT  (a Person key when the observer came from the population layer, else a Unit key).
//   TargetKey   = THE PERPETRATOR (the actor who did it), always PerceptionKeys.Unit(actor).
//   VictimKey   = WHOM/WHAT it was done to: a Unit key, a Person key (a civilian with no Unit), or a House key
//                 (property crimes). 0 means "no victim recorded" (e.g. a generic theft with no target unit).
namespace Zombera.Perception
{
    public struct WitnessRecord
    {
        public long ObserverKey;
        public long TargetKey;
        public WitnessKind Kind;
        public float TimeSeconds;
        public float X;
        public float Z;
        public uint Sequence;

        /// <summary>Whom/what the act was done to; 0 = none. Appended after <see cref="Sequence" /> on purpose.</summary>
        public long VictimKey;
    }
}
