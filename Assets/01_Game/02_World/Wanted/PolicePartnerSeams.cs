// Partner seams for the police host. Every seam has a null default that is safe with no partner present:
// no cars -> officers arrive on foot; no dialogue -> the stop resolves as surrender; no inventory -> nothing
// is confiscated and one line is logged. The real adapters ship as separate diffs against each partner.
using System;
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Wanted.Host
{
    /// <summary>Traffic's directed-car surface (RequestDirectedCar / CarArrived / ReleaseDirectedCar / failure).</summary>
    public interface IPoliceCarSource
    {
        bool IsAvailable { get; }
        bool TryRequestCar(Vector3 destination, int stars, out int carId);
        bool ReleaseCar(int carId);
        event Action<int, Vector3, Vector3> CarArrived;
        event Action<int> CarFailed;
    }

    /// <summary>Dialogue's police option set. Returning true means the outcome will arrive later.</summary>
    public interface IPoliceStopPresenter
    {
        bool TryPresentStop(Unit officer, Unit target, int stars);
    }

    /// <summary>Inventory's evidence-locker confiscation. Returns the number of item instances moved.</summary>
    public interface IStolenGoodsConfiscator
    {
        int ConfiscateStolen(Unit from, string stationHouseId);
    }

    /// <summary>The no-dialogue default: the stop is resolved immediately as a surrender by the brain.</summary>
    public sealed class NullPoliceStopPresenter : IPoliceStopPresenter
    {
        public static readonly NullPoliceStopPresenter Instance = new();

        public bool TryPresentStop(Unit officer, Unit target, int stars)
        {
            return false;
        }
    }

    /// <summary>The no-inventory default: nothing is confiscated, and the absence is logged exactly once.</summary>
    public sealed class NullStolenGoodsConfiscator : IStolenGoodsConfiscator
    {
        public static readonly NullStolenGoodsConfiscator Instance = new();

        private static bool _logged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _logged = false;
        }

        public int ConfiscateStolen(Unit from, string stationHouseId)
        {
            if (!_logged)
            {
                _logged = true;
                Debug.Log("[Wanted] no stolen-goods confiscator installed — stops will not move stolen items");
            }
            return 0;
        }
    }
}
