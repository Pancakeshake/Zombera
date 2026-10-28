// One queued death-to-turn entry: everything needed to spawn the zombie when its timer fires.

using UnityEngine;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     A turn waiting for its due time. A value type so the scheduler can keep it in one list
    ///     without per-entry heap objects.
    /// </summary>
    public struct PendingTurn
    {
        public string UnitId;
        public double DueTime;
        public Vector3 Position;
        public float Yaw;
        public string BodyHint;

        /// <summary>Population layer id of the dead unit, or -1 when it did not come from the population layer.</summary>
        public int PersonId;

        public PendingTurn(string unitId, double dueTime, Vector3 position, float yaw, string bodyHint,
            int personId = -1)
        {
            UnitId = unitId;
            DueTime = dueTime;
            Position = position;
            Yaw = yaw;
            BodyHint = bodyHint;
            PersonId = personId;
        }
    }
}
