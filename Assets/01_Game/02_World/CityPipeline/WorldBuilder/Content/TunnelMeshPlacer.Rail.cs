using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed partial class TunnelMeshPlacer
    {
        private static bool _railMidWarned;

        /// <summary>Adds rail bores without clearing the road tunnel runtime registry or its hierarchy.</summary>
        public void PlaceAdditional(
            IReadOnlyList<MountainTunnel> tunnels,
            Transform parent,
            RoadNetworkSettings settings)
        {
            if (tunnels == null || tunnels.Count == 0 || settings == null || parent == null)
                return;
            if (settings.tunnelMidPrefab == null)
            {
                if (!_railMidWarned)
                {
                    _railMidWarned = true;
                    Debug.LogWarning("missing_tunnel_mid: Rail tunnels require tunnelMidPrefab.");
                }
                return;
            }

            var root = EnsureChild(parent, "RailTunnels");
            DestroyExistingBores(root);
            for (var i = 0; i < tunnels.Count; i++)
                PlaceOne(tunnels[i], root, settings);
        }
    }
}
