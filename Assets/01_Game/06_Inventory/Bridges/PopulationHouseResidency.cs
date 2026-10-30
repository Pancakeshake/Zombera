using Zombera.World.Population;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// D4/D5 residency over <see cref="PopulationService" />: stable-key residents, per-person
    /// living state, and the derived wealth tier. Before <c>IsBootstrapped</c> every read behaves
    /// like the seam's null object. The resident buffer is reused; it only grows once per world.
    /// </summary>
    /// <remarks>
    /// "Living" follows the World Lab's resident snapshot: <c>living = residents - turned - dead</c>
    /// (fled / collapsed / infected still count as living). An unknown person id is treated as living
    /// so a missing record can never make an occupied house lapse to unowned.
    /// </remarks>
    public sealed class PopulationHouseResidency : IHouseResidency, IHouseResidencyQuery
    {
        private const int InitialBufferSize = 32;

        private int[] _residents = new int[InitialBufferSize];

        public int CopyResidentsByStableKey(string stableKey, int[] buffer)
        {
            return TryGetService(out var service)
                ? service.CopyResidentsByStableKey(stableKey, buffer)
                : 0;
        }

        public bool TryGetPersonAlive(int personId, out bool aliveHuman)
        {
            aliveHuman = false;
            if (!TryGetService(out var service) || !service.TryGetPerson(personId, out var view))
            {
                return false;
            }

            aliveHuman = IsLiving(view.State);
            return true;
        }

        public bool TryGetHouseWealth(string stableKey, out int tier0to3)
        {
            tier0to3 = 0;
            if (!TryGetService(out var service) ||
                !service.TryGetHouseWealthByStableKey(stableKey, out var wealth))
            {
                return false;
            }

            tier0to3 = (int)wealth;
            return true;
        }

        /// <summary>Aggregate D4 read: residents (total) and how many are still living.</summary>
        public bool TryGetResidency(string stableKey, out int residents, out int living)
        {
            residents = 0;
            living = 0;
            if (!TryGetService(out var service))
            {
                return false;
            }

            var total = service.CopyResidentsByStableKey(stableKey, _residents);
            if (total > _residents.Length)
            {
                _residents = new int[total];
                total = service.CopyResidentsByStableKey(stableKey, _residents);
            }

            residents = total;
            var count = total < _residents.Length ? total : _residents.Length;
            for (var i = 0; i < count; i++)
            {
                if (!TryGetPersonAlive(_residents[i], out var aliveHuman))
                {
                    living++;
                    continue;
                }

                if (aliveHuman)
                {
                    living++;
                }
            }

            return residents > 0;
        }

        public static bool IsLiving(PersonState state)
        {
            return state != PersonState.Turned && state != PersonState.Dead;
        }

        private static bool TryGetService(out PopulationService service)
        {
            service = PopulationService.Instance;
            return service != null && service.IsBootstrapped;
        }
    }
}
