// Integer station and city-total officer staffing derived from a city's resident count.
namespace Zombera.Wanted
{
    public static class PoliceStaffing
    {
        // City total agreed with Population: max(2 x stations, floor(residents / 150)).
        public static int OfficersForCity(int residents)
        {
            if (residents <= 0) return 0;
            int stations = StationCount(residents);
            int minimum = 2 * stations;
            int byResidents = residents / 150;
            return byResidents > minimum ? byResidents : minimum;
        }

        public static int StationCount(int residents)
        {
            if (residents <= 0) return 0;
            return 1 + residents / 1500;
        }
    }
}
