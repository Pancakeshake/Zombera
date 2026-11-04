// Poster-side port: the host turns a plot and a type into a JobSpec and answers whether one is open.
namespace Zombera.Farming
{
    public interface IFarmJobPosting
    {
        bool HasOpenJob(long plotId, string typeId);

        void Post(long plotId, string typeId, float workMinutes);
    }
}
