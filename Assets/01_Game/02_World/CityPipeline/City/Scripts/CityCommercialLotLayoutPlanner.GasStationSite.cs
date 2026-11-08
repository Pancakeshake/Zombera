using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     GS1 gas-station site for <see cref="CityCommercialLotLayoutPlanner"/>.
    ///     <para>
    ///     Scope: this partial only turns the lot-local <see cref="GasStationSiteLayout"/> into city XZ
    ///     geometry data (walkways, parking bays, forecourt paving) and one shop slot. It is the hook for
    ///     a later prop consumer (canopy, pumps, sign, tanks); no such consumer is added here.
    ///     </para>
    /// </summary>
    public static partial class CityCommercialLotLayoutPlanner
    {
        // Rect arithmetic at a large world origin can widen a 72 m lot by a few float ULPs.
        private const float SiteTolerance = 1e-3f;

        public static bool SupportsGasStationSite(Rect lot, BlockFace face)
        {
            var frontage = FrontageLength(lot, face);
            var depth = CrossLength(lot, face);
            return frontage >= GasStationSiteLayout.MinWidth - SiteTolerance &&
                   frontage <= GasStationSiteLayout.MaxWidth + SiteTolerance &&
                   depth >= GasStationSiteLayout.MinDepth - SiteTolerance &&
                   depth <= GasStationSiteLayout.MaxDepth + SiteTolerance;
        }

        public static bool TryGetGasStationSiteParts(Rect lot, Rect blockBounds, BlockFace streetFace,
            CommercialLotKind kind, List<GasSitePart> worldParts)
        {
            if (worldParts == null || kind != CommercialLotKind.GasStationSite ||
                !SupportsGasStationSite(lot, streetFace))
                return false;

            var frontage = Mathf.Clamp(FrontageLength(lot, streetFace),
                GasStationSiteLayout.MinWidth, GasStationSiteLayout.MaxWidth);
            var depth = Mathf.Clamp(CrossLength(lot, streetFace),
                GasStationSiteLayout.MinDepth, GasStationSiteLayout.MaxDepth);
            var local = GasStationSiteLayout.Build(frontage, depth);
            for (var i = 0; i < local.Count; i++)
            {
                var part = local[i];
                worldParts.Add(new GasSitePart(part.Kind, part.Name,
                    MapLocalRectToWorld(lot, streetFace, part.Rect),
                    MapLocalDirToWorld(streetFace, part.Dir)));
            }

            return true;
        }

        // ── Lot-local ↔ world mapping (proper rotations only, det +1) ─────

        /// <summary>Maps a lot-local (u east, v away from the road) point into world XZ.</summary>
        public static Vector2 MapLocalToWorld(Rect lot, BlockFace face, Vector2 local)
        {
            return face switch
            {
                BlockFace.South => new Vector2(lot.xMin + local.x, lot.yMin + local.y),
                BlockFace.North => new Vector2(lot.xMax - local.x, lot.yMax - local.y),
                BlockFace.East => new Vector2(lot.xMax - local.y, lot.yMin + local.x),
                _ => new Vector2(lot.xMin + local.y, lot.yMax - local.x)
            };
        }

        /// <summary>Inverse of <see cref="MapLocalToWorld"/>: recovers (u, v) from world XZ.</summary>
        public static Vector2 MapWorldToLocal(Rect lot, BlockFace face, Vector2 world)
        {
            return face switch
            {
                BlockFace.South => new Vector2(world.x - lot.xMin, world.y - lot.yMin),
                BlockFace.North => new Vector2(lot.xMax - world.x, lot.yMax - world.y),
                BlockFace.East => new Vector2(world.y - lot.yMin, lot.xMax - world.x),
                _ => new Vector2(lot.yMax - world.y, world.x - lot.xMin)
            };
        }

        public static Rect MapLocalRectToWorld(Rect lot, BlockFace face, Rect local)
        {
            return MinMax(MapLocalToWorld(lot, face, local.min),
                MapLocalToWorld(lot, face, local.max));
        }

        public static Rect MapWorldRectToLocal(Rect lot, BlockFace face, Rect world)
        {
            return MinMax(MapWorldToLocal(lot, face, world.min),
                MapWorldToLocal(lot, face, world.max));
        }

        public static GasLaneDir MapLocalDirToWorld(BlockFace face, GasLaneDir dir)
        {
            var turn = face switch
            {
                BlockFace.North => 2,
                BlockFace.East => 3,
                BlockFace.West => 1,
                _ => 0
            };
            return (GasLaneDir)(((int)dir + turn) % 4);
        }

        public static GasLaneDir MapWorldDirToLocal(BlockFace face, GasLaneDir dir)
        {
            var turn = face switch
            {
                BlockFace.North => 2,
                BlockFace.East => 1,
                BlockFace.West => 3,
                _ => 0
            };
            return (GasLaneDir)(((int)dir + turn) % 4);
        }

        private static Rect MinMax(Vector2 a, Vector2 b)
        {
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y),
                Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        // ── Planner hooks ───────────────────────────────────────────────

        private static CommercialLotPlan BuildGasStationSitePlan(Rect lot, BlockFace face,
            IReadOnlyList<CityAssembledBuildingCatalogEntry> candidates)
        {
            var plan = new CommercialLotPlan
            {
                Type = SupportsGasStationSite(lot, face)
                    ? CommercialLayoutType.GasStationSite
                    : CommercialLayoutType.Single
            };
            if (plan.Type == CommercialLayoutType.Single)
                return plan;

            var parts = new List<GasSitePart>();
            if (!TryGetGasStationSiteParts(lot, lot, face, CommercialLotKind.GasStationSite, parts))
                return plan;

            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].Kind != GasSitePartKind.Building)
                    continue;
                plan.Slots.Add(new CommercialShopSlot
                {
                    SlotRect = parts[i].Rect,
                    StreetFace = face,
                    Entry = FindGasStationEntry(candidates)
                });
                break;
            }

            return plan;
        }

        private static CityAssembledBuildingCatalogEntry FindGasStationEntry(
            IReadOnlyList<CityAssembledBuildingCatalogEntry> candidates)
        {
            if (candidates == null)
                return null;
            for (var i = 0; i < candidates.Count; i++)
            {
                var entry = candidates[i];
                // id is the prefab name (CityAssembledBuildingCatalogLoader.cs:31); the entry has no
                // displayName field, so id is the only catalogue name to match.
                if (entry?.id != null &&
                    entry.id.IndexOf("Gas Station", StringComparison.OrdinalIgnoreCase) >= 0)
                    return entry;
            }

            return null;
        }

        private static void BuildGasStationSiteGeometry(Rect lot, BlockFace face, Geometry geometry)
        {
            geometry.Type = CommercialLayoutType.GasStationSite;
            var parts = new List<GasSitePart>();
            if (!TryGetGasStationSiteParts(lot, lot, face, CommercialLotKind.GasStationSite, parts))
                return;

            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                switch (part.Kind)
                {
                    case GasSitePartKind.Apron:
                    case GasSitePartKind.PedRoute:
                    case GasSitePartKind.ZebraCrossing:
                        geometry.WalkwayRects.Add(part.Rect);
                        break;
                    case GasSitePartKind.ParkingBay:
                    case GasSitePartKind.AccessibleBay:
                        geometry.ParkingRects.Add(part.Rect);
                        break;
                    case GasSitePartKind.Lane:
                    case GasSitePartKind.CurbCut:
                    case GasSitePartKind.FuelIsland:
                    case GasSitePartKind.FuelDeliveryZone:
                    case GasSitePartKind.AccessibleHatch:
                        geometry.PavingRects.Add(part.Rect);
                        break;
                }
            }
        }

        // CityCommercialParkingStripes.SideDriveGapMeters is private; the facing-row inset uses it.
        private const float StripeSideGap = 3.5f;

        /// <summary>
        ///     Site stripes come from the bay rects only: their union is one bay column, so
        ///     <see cref="CityCommercialParkingStripes.AppendStripeRects"/> draws lines across the column
        ///     and the stall row noses away from the local East aisle (local +u).
        /// </summary>
        private static void AppendGasStationSiteStripes(List<Rect> bays, BlockFace face, List<Rect> rects)
        {
            if (bays.Count == 0)
                return;

            var column = bays[0];
            for (var i = 1; i < bays.Count; i++)
            {
                var bay = bays[i];
                column = Rect.MinMaxRect(
                    Mathf.Min(column.xMin, bay.xMin), Mathf.Min(column.yMin, bay.yMin),
                    Mathf.Max(column.xMax, bay.xMax), Mathf.Max(column.yMax, bay.yMax));
            }

            var nose = FaceOf(MapLocalDirToWorld(face, GasLaneDir.East));
            var raw = new List<Rect>(16);
            CityCommercialParkingStripes.AppendStripeRects(StripeSource(column, nose), nose, raw);
            for (var i = 0; i < raw.Count; i++)
            {
                var clipped = Intersect(raw[i], column);
                if (clipped.width >= CityCommercialParkingStripes.MinStripeMeters &&
                    clipped.height >= CityCommercialParkingStripes.MinStripeMeters)
                    rects.Add(clipped);
            }
        }

        /// <summary>
        ///     The bay column is only 5.5 m deep, below <c>MinParkingSpanMeters</c>. Pad the source to
        ///     the minimum span on the aisle side and undo the facing-row side inset, then clip back.
        /// </summary>
        private static Rect StripeSource(Rect column, BlockFace nose)
        {
            var clear = CityCommercialParkingStripes.StallDepthMeters + StripeSideGap;
            var span = CityCommercialParkingStripes.MinParkingSpanMeters;
            return nose switch
            {
                BlockFace.East => Rect.MinMaxRect(column.xMax - span, column.yMin - clear,
                    column.xMax, column.yMax + clear),
                BlockFace.West => Rect.MinMaxRect(column.xMin, column.yMin - clear,
                    column.xMin + span, column.yMax + clear),
                BlockFace.North => Rect.MinMaxRect(column.xMin - clear, column.yMax - span,
                    column.xMax + clear, column.yMax),
                _ => Rect.MinMaxRect(column.xMin - clear, column.yMin,
                    column.xMax + clear, column.yMin + span)
            };
        }

        private static Rect Intersect(Rect a, Rect b)
        {
            return Rect.MinMaxRect(
                Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin),
                Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));
        }

        private static BlockFace FaceOf(GasLaneDir dir)
        {
            return dir switch
            {
                GasLaneDir.North => BlockFace.North,
                GasLaneDir.East => BlockFace.East,
                GasLaneDir.South => BlockFace.South,
                _ => BlockFace.West
            };
        }
    }
}
