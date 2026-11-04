// Narrow seam the poster uses to bind a store provider to the plot it is about to test.
namespace Zombera.Farming
{
    public interface IFarmStoreScope
    {
        void BindPlot(long plotId);
    }
}
