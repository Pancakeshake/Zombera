// Serialized shape of a pending turn. Field names are lowercase on purpose: they are the save keys.

using System;
using UnityEngine;

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Save payload for one pending turn. <see cref="remainingSeconds" /> is relative to the save time,
    ///     so loading does not depend on the clock the save was made on.
    /// </summary>
    [Serializable]
    public class PendingTurnSave
    {
        public string unitId;
        public float remainingSeconds;
        public Vector3 position;
        public float yaw;
        public string bodyHint;

        /// <summary>Population layer id, or -1 when the dead unit did not come from the population layer.</summary>
        public int PersonId = -1;
    }
}
