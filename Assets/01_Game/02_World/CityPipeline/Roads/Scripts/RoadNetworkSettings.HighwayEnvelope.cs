using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Brief 29 P2 — the highway envelope's cut/fill caps. Split out of <c>RoadNetworkSettings.cs</c> to
    ///     keep that file under 500 lines; the serialized field names, tooltips and code defaults are unchanged
    ///     and no existing field moved.
    /// </summary>
    public sealed partial class RoadNetworkSettings
    {
        [Tooltip("Maximum cut (m) the highway corridor envelope may make below the sampled ground.")]
        [Min(0f)] public float maxHighwayCutMeters = 15f;

        [Tooltip("Maximum embankment fill (m) the highway corridor envelope may place above the sampled ground.")]
        [Min(0f)] public float maxHighwayFillMeters = 6f;
    }
}
