using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Brief 41 — third-city ring avoidance tunables for inter-city highways. Kept in its own partial
    ///     because <c>RoadNetworkSettings.cs</c> is already at the 500-line budget; no existing field moved.
    /// </summary>
    /// <remarks>
    ///     The toggle is stored NEGATED on purpose. The offline harness builds its settings from the shipped
    ///     asset YAML into an uninitialized object, so a serialized field the asset predates reads as its
    ///     zero value — with <c>avoidForeignCityRings = true</c> that would silently mean "off" in every
    ///     chain run. A <c>disable…</c> flag therefore defaults to on in both Unity (field initializer) and
    ///     the offline loader (zero).
    /// </remarks>
    public sealed partial class RoadNetworkSettings
    {
        [Tooltip("Turns OFF the inter-city highway rule that hard-blocks every OTHER city's arterial ring " +
                 "(the same ring the highway anchor uses), so a route cannot pass through a third city.")]
        public bool disableForeignCityRingAvoidance;

        [Tooltip("Meters added around a foreign city's anchor ring before it is blocked. The anchor rect " +
                 "already carries the city's flat margin; this is extra clearance for the road shoulder. " +
                 "0 keeps the built-in 20 m default.")]
        [Min(0f)] public float highwayForeignRingClearanceMeters = 20f;
    }
}



