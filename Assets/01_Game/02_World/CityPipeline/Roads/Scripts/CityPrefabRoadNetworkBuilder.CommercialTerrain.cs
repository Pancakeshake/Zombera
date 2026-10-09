using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Commercial block-layout terrain painting for
    ///     <see cref="CityPrefabRoadNetworkBuilder"/>: paints the shared walkway
    ///     + parking zones of a <see cref="CityCommercialBlockLayout"/>, plus
    ///     white stall stripes over the parking asphalt.
    /// </summary>
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        /// <summary>
        ///     Paints the shared zones of a block-level commercial layout:
        ///     walkway along the street edge, parking in front of the stores,
        ///     and stall stripes over the parking.
        /// </summary>
        // PAINTING IS GENERATION, AND THE CONTEXT TYPE IS EDITOR-ONLY. DistrictTerrainPaintContext is a private
        // struct declared inside an editor-only region of CityPrefabRoadNetworkBuilder.Districts.LotTerrain.cs, so
        // it does not exist in a player - and simply naming it in a parameter list is enough to fail the build with
        // CS0246 even though the body could never run. The only caller (Districts.LotTerrain.cs:236) is inside that
        // same editor-only region, so nothing is lost by compiling this out of a player.
#if UNITY_EDITOR
        private static void PaintCommercialBlockLayout(
            CityCommercialBlockLayout layout, DistrictTerrainPaintContext ctx,
            ref int paintedLots, ref int subZoneCount)
        {
            EnsureBlockLayoutZones(layout);

            var commercialLayout = ctx.TerrainLayout != null
                ? ctx.TerrainLayout.GetLayout(CityDistrictType.Commercial)
                : null;
            var walkwayLayer = commercialLayout != null ? commercialLayout.footpathTextureIndex : -1;
            var parkingLayer = commercialLayout != null ? commercialLayout.drivewayTextureIndex : -1;
            var stripeLayer = commercialLayout != null ? commercialLayout.paintStripeTextureIndex : -1;

            var zones = new List<LotSubZone>(
                layout.WalkwayZones.Count + layout.ParkingZones.Count * 8);

            // Stall stripes are collected as raw rects and drawn as geometry. They cannot be painted:
            // a stripe is 0.55 m wide against a ~1.95 m splatmap texel, so the alphamap quantises it
            // to nothing or to a full-width blob.
            var stripeRects = stripeLayer >= 0 ? new List<Rect>(64) : null;
            for (var i = 0; i < layout.WalkwayZones.Count; i++)
            {
                if (walkwayLayer < 0)
                    break;

                zones.Add(new LotSubZone
                {
                    TextureLayerIndex = walkwayLayer,
                    Bounds = layout.WalkwayZones[i],
                    HeightOffset = 0.015f,
                    DisplayName = "CommercialWalkway",
                    Sharp = true
                });
            }

            for (var i = 0; i < layout.ParkingZones.Count; i++)
            {
                if (parkingLayer < 0)
                    break;

                var parking = layout.ParkingZones[i];
                zones.Add(new LotSubZone
                {
                    TextureLayerIndex = parkingLayer,
                    Bounds = parking,
                    HeightOffset = 0f,
                    DisplayName = "CommercialParking",
                    Sharp = true
                });

                CityCommercialParkingStripes.AppendStripeRects(
                    parking, layout.ParkingCarFacing, stripeRects);
            }

            if (zones.Count == 0)
                return;

            CityLotTerrainPainter.PaintLotSubZones(zones, ctx.Config, blendMeters: 0f, clipRect: ctx.CityBounds);

            // One merged quad mesh for the whole block rather than one object per stripe, parented to
            // the block so a regenerated block replaces its own stripes instead of accumulating them.
            // Visual only - the terrain collider already covers the ground.
            if (stripeRects != null && stripeRects.Count > 0)
            {
                CityParkingStripeMeshBuilder.Build(
                    layout.transform, stripeRects, layout.transform.position.y);
            }

            subZoneCount += zones.Count;
            paintedLots++;
        }
#endif

        /// <summary>
        ///     Rehydrates walkway/parking lists when they were lost (previously
        ///     non-serialized readonly fields) by rebuilding the block plan.
        /// </summary>
        private static void EnsureBlockLayoutZones(CityCommercialBlockLayout layout)
        {
            if (layout == null || layout.ParkingZones.Count > 0)
                return;

            var marker = layout.GetComponentInParent<CityNamedAreaMarker>();
            if (marker == null)
                return;

            var localBlock = marker.BoundsXZ;
            if (localBlock.width < 8f || localBlock.height < 8f)
                return;

            var plan = CityCommercialBlockLayoutPlanner.TryBuild(
                localBlock, marker.CityCenterXZ, marker.GetInstanceID());
            if (plan == null)
                return;

            var world = marker.GetHubShiftedBoundsXZ();
            var shift = world.min - localBlock.min;
            layout.Style = plan.Style;
            layout.ParkingCarFacing = plan.ParkingCarFacing;
            layout.WalkwayZones.Clear();
            layout.ParkingZones.Clear();
            for (var i = 0; i < plan.Walkways.Count; i++)
            {
                var r = plan.Walkways[i];
                layout.WalkwayZones.Add(new Rect(r.x + shift.x, r.y + shift.y, r.width, r.height));
            }

            for (var i = 0; i < plan.Parking.Count; i++)
            {
                var r = plan.Parking[i];
                layout.ParkingZones.Add(new Rect(r.x + shift.x, r.y + shift.y, r.width, r.height));
            }
        }
    }
}
