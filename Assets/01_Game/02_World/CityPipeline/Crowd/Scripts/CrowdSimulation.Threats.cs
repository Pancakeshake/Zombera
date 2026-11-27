using UnityEngine;

namespace Zombera.World.Crowd
{
    public sealed partial class CrowdSimulation
    {
        /// <summary>
        ///     Arms or clears the threat-owned run for one civilian. This is deliberately separate from
        ///     <see cref="SetFleeing"/> (stealth/dialogue), so clearing a threat cannot end that run.
        ///     False when the id is not active.
        /// </summary>
        public bool SetThreatFleeing(int civilianId, bool fleeing, Vector2 threatXZ)
        {
            for (var i = 0; i < _civilians.Count; i++)
            {
                var civilian = _civilians[i];
                if (civilian.Id != civilianId) continue;

                civilian.Walker?.SetThreatFleeing(fleeing,
                    new Vector3(threatXZ.x, 0f, threatXZ.y));
                SyncKinematics(civilian);
                return true;
            }

            return false;
        }
    }
}
