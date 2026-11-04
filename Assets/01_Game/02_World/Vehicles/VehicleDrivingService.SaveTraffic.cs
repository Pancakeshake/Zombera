// Scope: the traffic seam for restored cars — reserves a spawn-exclusion area once the traffic system exposes one.
using UnityEngine;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        /// <summary>
        ///     Reserves traffic-free space around a restored car. Awaits Traffic's
        ///     <c>int AddSpawnExclusion(Vector3 position, float radius)</c> hook; until it lands this returns -1.
        /// </summary>
        private int ReserveTrafficSpace(Vector3 position, float radius)
        {
            _ = position;
            _ = radius;
            return -1;
        }

        /// <summary>
        ///     Releases a reservation made by <see cref="ReserveTrafficSpace"/>. Awaits Traffic's
        ///     <c>bool RemoveSpawnExclusion(int handle)</c> hook; until it lands this does nothing.
        /// </summary>
        private void ReleaseTrafficSpace(int handle)
        {
            _ = handle;
        }

        private void ReleaseRestoreExclusion(DrivableVehicle vehicle)
        {
            if (vehicle == null || vehicle.TrafficExclusionHandle < 0) return;

            ReleaseTrafficSpace(vehicle.TrafficExclusionHandle);
            vehicle.SetTrafficExclusionHandle(-1);
        }
    }
}
