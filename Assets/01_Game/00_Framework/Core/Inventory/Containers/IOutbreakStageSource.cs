namespace Zombera.Inventory
{
    public interface IOutbreakStageSource
    {
        OutbreakStage GetStage(WorldPoint p);
    }
}
