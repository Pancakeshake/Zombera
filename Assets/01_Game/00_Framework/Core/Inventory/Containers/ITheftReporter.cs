namespace Zombera.Inventory
{
    public interface ITheftReporter
    {
        int ReportTheft(object actor, WorldPoint p, long ownerStolenKey);
    }
}
