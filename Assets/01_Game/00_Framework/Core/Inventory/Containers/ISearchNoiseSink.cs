namespace Zombera.Inventory
{
    public interface ISearchNoiseSink
    {
        void Publish(WorldPoint p, float radiusM, object source);
    }
}
