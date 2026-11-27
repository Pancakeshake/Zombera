using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The whole stage 17-19 town lot pass in one call: the pad filter, the dry/water block trim,
    ///     denser residential lots, the river-belt re-home and the edge blocks. The lab map review and
    ///     the editor's named-area marker loop both run this same sequence.
    /// </summary>
    public static partial class CityLotFlow
    {
        /// <summary>Everything the lot pass reads from the world around one settlement.</summary>
        public struct TownInput
        {
            public LandformField Field;
            public LandformField Natural;
        /// <summary>Ground the flood band is judged on, before any city reshaping; Natural when unset.</summary>
        public LandformField Flood;
            public InlandWaterFootprintPlan Water;
            public byte[] WaterMask;
            public float SeaLevel;
            public (byte[] Sites, byte[] Tiers)? Terrace;
            public int SiteIndex;
            public IReadOnlyList<RoadPolyline> Roads;
            public List<(Vector2 A, Vector2 B)> Rail;
            public Vector2 Center;
            public int Seed;
            public System.Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> OnLot;
            public List<Rect> EdgePlacement;
            /// <summary>Street-first towns already carry their edge blocks; no extra estate pass.</summary>
            public bool SkipEdgeLots;
            /// <summary>The town's road list is the grid itself; do not prune it to blocks.</summary>
            public bool StreetFirst;
            /// <summary>The layout gates own Town and SmallTown; cities, villages and hamlets keep R62.</summary>
            public CitySiteType SiteType;

            public bool TownLayout => SiteType == CitySiteType.Town || SiteType == CitySiteType.SmallTown;
        }

        public sealed class TownLotPlan
        {
            public List<CityNamedArea> Blocks;
            public List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> Planned;
            public List<CityGroundLot> Lots;
            public List<RoadPolyline> Roads;
            public int CapacityLots;
        }

        public static TownLotPlan PlanTown(IReadOnlyList<CityNamedArea> blocks, TownInput input) =>
            Plan(blocks, null, input);

        /// <summary>
        ///     The editor's named-area marker loop. A marker carries the same lot-plan inputs as the
        ///     block it was spawned from, so a trimmed block round-trips back to its marker.
        /// </summary>
        public static TownLotPlan PlanTownFromMarkers(IReadOnlyList<CityNamedAreaMarker> markers, TownInput input) =>
            Plan(null, markers, input);

        private static TownLotPlan Plan(IReadOnlyList<CityNamedArea> source,
            IReadOnlyList<CityNamedAreaMarker> markers, TownInput input)
        {
            var blockList = ToBlocks(source, markers);
            var roadList = CopyRoads(input.Roads);
            var capacity = CountLayoutLots(blockList, input.Seed);
            ApplyPadFilter(blockList, ref roadList, input);
            var trimmed = TrimBlocksToDry(input.Field, input.Water, input.WaterMask, input.SeaLevel,
                input.Terrace, input.SiteIndex, blockList);
            var plan = new TownLotPlan
            {
                Blocks = new List<CityNamedArea>(trimmed),
                Roads = roadList,
                CapacityLots = capacity,
                Planned = new List<(CityNamedArea, IReadOnlyList<CityGroundLot>)>(trimmed.Count),
                Lots = new List<CityGroundLot>(trimmed.Count)
            };
            var rng = new System.Random(input.Seed);
            // Only street-first towns carry the grid itself; the grid is already cut to the blocks
            // that survive, so the other passes still prune their plan streets to the town.
            if (!input.StreetFirst)
                TrimRoadsToBlocks(plan.Blocks, plan.Roads);
            else
            {
                // Join what the water trim leaves: a street it removes later cannot hold a district.
                plan.Roads = CityGroundModel.TrimWaterRoads(plan.Roads, input.Water?.SourcePlan);
                // The join samples a run's points; with the far tails gone it links from the near stretch.
                TrimFarShoreRuns(plan.Blocks, plan.Roads);
                JoinStreetComponents(plan.Blocks, plan.Roads, input);
                KeepMainBlockCluster(plan.Blocks, plan.Roads);
                PruneOrphanRoads(plan.Blocks, plan.Roads);
            }

            SplitBridgeSpans(plan.Roads, input);

            PlanBlocks(plan, input, rng);
            AddEdgeLots(plan, input, rng);
            AddShoreLots(plan, input, rng);
            WorldRailPlanner.KeepPlanOffRail(plan, input.Rail);
            return plan;
        }

        private static List<CityNamedArea> ToBlocks(IReadOnlyList<CityNamedArea> source,
            IReadOnlyList<CityNamedAreaMarker> markers)
        {
            if (source != null)
                return new List<CityNamedArea>(source);
            var blocks = new List<CityNamedArea>(markers?.Count ?? 0);
            if (markers == null)
                return blocks;
            // ReferenceEquals, not !=: a detached marker has no native object and Unity's overloaded
            // == reports it as null, which would drop every block in the scene-free pass.
            for (var i = 0; i < markers.Count; i++)
                if (!ReferenceEquals(markers[i], null))
                    blocks.Add(markers[i].ToArea());
            return blocks;
        }

        private static List<RoadPolyline> CopyRoads(IReadOnlyList<RoadPolyline> roads) =>
            roads == null ? new List<RoadPolyline>() : new List<RoadPolyline>(roads);

        private static void ApplyPadFilter(List<CityNamedArea> blocks, ref List<RoadPolyline> roads,
            TownInput input)
        {
            if (input.Terrace is not { } maps || input.Field == null ||
                System.Array.IndexOf(maps.Sites, (byte)(input.SiteIndex + 1)) < 0)
                return;
            var mask = (byte)(input.SiteIndex + 1);
            var keptRoads = new List<RoadPolyline>(roads.Count);
            for (var i = 0; i < roads.Count; i++)
                if (roads[i].isShoreAccess || RoadOnPad(input.Field, input.Water, input.WaterMask,
                        input.SeaLevel, maps.Sites, roads[i], mask))
                    keptRoads.Add(roads[i]);
            roads = keptRoads;
            var keptBlocks = new List<CityNamedArea>(blocks.Count);
            for (var i = 0; i < blocks.Count; i++)
                if (BlockOnPad(input.Field, input.Water, input.WaterMask, input.SeaLevel, maps.Sites,
                        blocks[i], mask))
                    keptBlocks.Add(blocks[i]);
            blocks.Clear();
            blocks.AddRange(keptBlocks);
        }

        /// <summary>A parcel whose natural ground is in the flood band is yard, never a lot.</summary>
        private static List<CityGroundLot> KeepLotsOutOfFloodplain(List<CityGroundLot> lots, TownInput input)
        {
            var plan = input.Water?.SourcePlan;
            var flood = input.Flood ?? input.Natural;
            if (plan?.WaterClass == null || flood == null || input.Field == null)
                return lots;
            var kept = new List<CityGroundLot>(lots.Count);
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                var footprint = lot.Building != null && lot.Building.Length >= 3 ? lot.Building : lot.Outline;
                if (CityLotProfilePlanner.IsFloodplain(footprint, plan, flood, input.Field) ||
                    OnRaisedFill(footprint, input))
                    continue;
                kept.Add(lot);
            }

            return kept;
        }

        /// <summary>
        ///     A parcel the zone plan's grading filled more than a pad may stand above the land (padLift, 1.5 m)
        ///     stays yard: its pad would sit on made ground above the natural shore.
        /// </summary>
        private static bool OnRaisedFill(float[][] footprint, TownInput input)
        {
            if (footprint == null || input.Flood == null || input.Natural == null ||
                ReferenceEquals(input.Flood, input.Natural))
                return false;
            float graded = float.NegativeInfinity, natural = float.NegativeInfinity;
            Vector2 min = new(float.MaxValue, float.MaxValue), max = -min;
            foreach (var point in footprint)
            {
                graded = Mathf.Max(graded, LandformFieldSampling.SampleBilinear(input.Natural, point[0], point[1]));
                natural = Mathf.Max(natural, LandformFieldSampling.SampleBilinear(input.Flood, point[0], point[1]));
                min = Vector2.Min(min, new Vector2(point[0], point[1]));
                max = Vector2.Max(max, new Vector2(point[0], point[1]));
            }

            // Inland fill is the city's own terrace; only at the water's edge does a pad on it stand proud of the land.
            return graded - natural > 1.5f && CityRiverBelt.Overlaps(input.Water?.SourcePlan,
                Rect.MinMaxRect(min.x, min.y, max.x, max.y), 45f, allowOcean: true);
        }

        private static void PlanBlocks(TownLotPlan plan, TownInput input, System.Random rng)
        {
            for (var i = 0; i < plan.Blocks.Count; i++)
            {
                var block = plan.Blocks[i];
                // New estates use 400-600 m² lots: subdivide residential blocks denser instead of
                // taking more land from the river, the shore or the steep ground.
                // New estates use 400-600 m² lots: subdivide residential blocks denser instead of
                // taking more land from the river, the shore or the steep ground. A ring block
                // already carries its city-zoning lot scale from the layout.
                if (block.districtType == CityDistrictType.Residential && !block.lotScaleExplicit)
                    SetLotScale(block, Mathf.Max(0.45f, CityLotSubdivision.SizeScale(block) * 0.8f));
                var lots = CityLotSubdivision.Plan(block, rng, input.OnLot);
                lots = new List<CityGroundLot>(CityRiverBelt.ReserveLots(
                    lots, block, input.Field, input.Water, input.WaterMask, input.SeaLevel,
                    input.Terrace, input.SiteIndex));
                lots = KeepLotsOutOfFloodplain(lots, input);
                if (input.TownLayout)
                    lots = KeepLotsWithFrontStreet(lots, plan.Roads);
                plan.Planned.Add((block, lots));
                plan.Lots.AddRange(lots);
            }
        }

        private static void AddEdgeLots(TownLotPlan plan, TownInput input, System.Random rng)
        {
            if (input.SkipEdgeLots)
                return;
            var target = Mathf.CeilToInt(plan.CapacityLots * 1.10f);
            if (input.Field == null || plan.Lots.Count >= target)
                return;
            AddEdgeBlocks(input.Field, input.Natural, input.Water, input.WaterMask, input.SeaLevel,
                input.Terrace, input.SiteIndex, plan.Roads, input.Rail, input.Center, plan.Blocks,
                plan.Planned, plan.Lots, rng, target, input.OnLot,
                input.EdgePlacement ?? new List<Rect>());
        }

        /// <summary>
        ///     The per-site pad mask the exported terrace-sites.u8 holds, rebuilt from the live pads:
        ///     a cell belongs to the settlement whose pad wrote it.
        /// </summary>
        public static (byte[] Sites, byte[] Tiers)? TerraceFromPads(LandformField field,
            IReadOnlyList<CityFlattenPad> pads)
        {
            if (field?.WorldHeights == null || pads == null || pads.Count == 0)
                return null;
            var sites = new byte[field.WorldHeights.Length];
            var any = false;
            for (var p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null || !pad.HasSite)
                    continue;
                var bounds = pad.PlateauBoundsXZ;
                var x0 = Mathf.Max(0, Mathf.FloorToInt((bounds.xMin - field.OriginXZ.x) / field.CellSize));
                var z0 = Mathf.Max(0, Mathf.FloorToInt((bounds.yMin - field.OriginXZ.y) / field.CellSize));
                var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((bounds.xMax - field.OriginXZ.x) / field.CellSize));
                var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((bounds.yMax - field.OriginXZ.y) / field.CellSize));
                var site = (byte)Mathf.Clamp(pad.SiteIndex + 1, 1, 255);
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    if (!bounds.Contains(field.CellCenterXZ(x, z)))
                        continue;
                    sites[z * field.Width + x] = site;
                    any = true;
                }
            }
            return any ? (sites, new byte[sites.Length]) : null;
        }
    }
}
