// StealthCrowdAdapter — the World-side implementation of the AI's civilian seam. The crowd host lives in
// Zombera.World, so Zombera.AI cannot reference it; this component registers itself instead.
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.World.Crowd;

namespace Zombera.UI
{
    [AddComponentMenu("Zombera/UI/Stealth Crowd Adapter")]
    public sealed class StealthCrowdAdapter : MonoBehaviour, ICivilianStealthAdapter
    {
        private void OnEnable()
        {
            StealthActions.RegisterCivilianAdapter(this);
        }

        private void OnDestroy()
        {
            StealthActions.UnregisterCivilianAdapter(this);
        }

        /// <summary>Counts active bound civilians within the radius. Bounded by the crowd cap, no allocation.</summary>
        public int CountCiviliansNear(Vector3 position, float radius)
        {
            var crowd = CivilianCrowdSystem.Active;
            if (crowd == null || radius <= 0f) return 0;

            var radiusSquared = radius * radius;
            var count = 0;
            for (var i = 0; i < crowd.ActiveCivilianCount; i++)
            {
                if (!crowd.TryGetActiveCivilian(i, out var civilian)) continue;
                if (civilian.Transform == null) continue;
                if ((civilian.Transform.position - position).sqrMagnitude <= radiusSquared) count++;
            }

            return count;
        }

        public bool TryGetCivilian(int civilianId, out CivilianProbe civilian)
        {
            civilian = default;

            var crowd = CivilianCrowdSystem.Active;
            if (crowd == null) return false;

            for (var i = 0; i < crowd.ActiveCivilianCount; i++)
            {
                if (!crowd.TryGetActiveCivilian(i, out var snapshot)) continue;
                if (snapshot.Id != civilianId || snapshot.Transform == null) continue;

                civilian = ToProbe(in snapshot);
                return true;
            }

            return false;
        }

        /// <summary>Fills the caller's reused buffer with the active civilians inside the radius.</summary>
        public int FindCiviliansNear(Vector3 position, float radius, List<CivilianProbe> results)
        {
            if (results == null) return 0;
            results.Clear();

            var crowd = CivilianCrowdSystem.Active;
            if (crowd == null || radius <= 0f) return 0;

            var radiusSquared = radius * radius;
            for (var i = 0; i < crowd.ActiveCivilianCount; i++)
            {
                if (!crowd.TryGetActiveCivilian(i, out var snapshot)) continue;
                if (snapshot.Transform == null) continue;
                if ((snapshot.Transform.position - position).sqrMagnitude > radiusSquared) continue;

                results.Add(ToProbe(in snapshot));
            }

            return results.Count;
        }

        private static CivilianProbe ToProbe(in CivilianSnapshot snapshot)
        {
            var forward = snapshot.Transform.forward;
            var yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            return new CivilianProbe(
                snapshot.Id, snapshot.PersonId, snapshot.Transform.position, yaw, snapshot.IsFleeing);
        }

        /// <summary>
        ///     v1 has no public flee command: <c>CrowdSimulation.SetFleeing</c> is reachable only from inside the
        ///     crowd host, which exposes no setter. Reported instead of pretending the civilian panicked.
        /// </summary>
        public bool SetFleeing(int civilianId, bool fleeing)
        {
            return false;
        }
    }
}
