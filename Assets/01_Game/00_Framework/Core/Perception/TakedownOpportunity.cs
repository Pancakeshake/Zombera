// Result of evaluating a takedown: is it allowed, why not, and at what chance.
namespace Zombera.Perception
{
    public struct TakedownOpportunity
    {
        public bool Allowed;
        public TakedownBlockReason BlockReason;
        public float Success01;
    }
}
