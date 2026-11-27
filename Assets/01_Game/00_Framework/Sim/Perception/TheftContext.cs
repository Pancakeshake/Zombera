// Inputs of one thieving attempt (skill contest, local light, victim awareness and best witness).
namespace Zombera.Perception
{
    public struct TheftContext
    {
        public TheftKind Kind;
        public int ThievingLevel;
        public float Light01;
        public int VictimPerceptionLevel;
        public AwarenessState VictimAwareness;
        public bool ThiefBehindVictim;
        public bool ThiefCrouched;
        public int BystandersNearVictim;
        public float BestWitnessVisibility01;
        public bool PlayerOwnedHouse;
    }
}
