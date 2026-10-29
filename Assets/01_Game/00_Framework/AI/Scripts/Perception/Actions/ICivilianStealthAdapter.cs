// Civilian seam. Civilians are pooled bodies with no colliders and no Unit, and their host lives in Zombera.World,
// which already references Zombera.AI — so this assembly cannot reference it back. A World-side adapter registers
// itself with StealthActions.RegisterCivilianAdapter instead.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.AI.Perception.Actions
{
    /// <summary>Read-only view of one active street civilian.</summary>
    public readonly struct CivilianProbe
    {
        public CivilianProbe(int id, int personId, Vector3 position, float facingYaw, bool isFleeing)
        {
            Id = id;
            PersonId = personId;
            Position = position;
            FacingYaw = facingYaw;
            IsFleeing = isFleeing;
        }

        public int Id { get; }

        /// <summary>Population identity, or -1 for an anonymous crowd filler.</summary>
        public int PersonId { get; }

        public Vector3 Position { get; }

        /// <summary>Facing in degrees, 0 = +Z, 90 = +X (the perception core's yaw convention).</summary>
        public float FacingYaw { get; }

        public bool IsFleeing { get; }
    }

    /// <summary>Implemented by the World crowd adapter the HUD installs (see StealthCrowdAdapter).</summary>
    public interface ICivilianStealthAdapter
    {
        /// <summary>How many active civilians stand within <paramref name="radius" /> of the point.</summary>
        int CountCiviliansNear(Vector3 position, float radius);

        /// <summary>
        ///     Fills <paramref name="results" /> (cleared first, reused by the caller) with the active civilians
        ///     within <paramref name="radius" /> and returns the count. Crowd civilians have no colliders and no
        ///     Unit, so this enumeration is the only way the pickpocket pick can see them.
        /// </summary>
        int FindCiviliansNear(Vector3 position, float radius, List<CivilianProbe> results);

        /// <summary>Looks up one active civilian by its crowd id.</summary>
        bool TryGetCivilian(int civilianId, out CivilianProbe civilian);

        /// <summary>Orders a civilian to flee. False when the crowd host exposes no flee command (v1).</summary>
        bool SetFleeing(int civilianId, bool fleeing);
    }
}
