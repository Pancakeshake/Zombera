using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        // Set by the lot stage from the world artifacts so the marker loop runs the same
        // pad filter, water trim and river-belt re-home as the lab map build.
        internal LandformField LotField;
        internal LandformField LotNatural;
        internal InlandWaterFootprintPlan LotWater;
        internal byte[] LotWaterMask;
        internal float LotSeaLevel;
        internal (byte[] Sites, byte[] Tiers)? LotTerrace;
        internal IReadOnlyList<RoadPolyline> LotRoads;
        internal List<(Vector2 A, Vector2 B)> LotRail;
    }
}
