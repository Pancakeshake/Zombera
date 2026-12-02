// GodotResidentialLayoutScaler.cs — Wave 11 W11-A1 spacious human-scale residential floorplans:
// Prevents cramming 12-18 micro-rooms into small/standard residential footprints (<= 120 m²),
// enforces >= 3.20 m residential storey height, blocks flat-roofed house-courtyard on lots
// smaller than 14 m x 14 m, and guarantees roomy >= 2.60 m rooms with >= 1.15 m walkable doorways.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static class GodotResidentialLayoutScaler
    {
        public const float MinResidentialStoreyHeightM = 3.20f;
        public const float CompactHouseMaxAreaSqM = 120.0f;
        public const float MediumHouseMaxAreaSqM = 190.0f;
        public const float CourtyardMinSpanM = 14.0f;
        public const float MinRoomySpanM = 2.60f;
        public const float ResidentialInteriorDoorwayWidthM = 1.22f;
        private const float OuterMarginM = 0.45f;

        public static bool IsCourtyardLayout(string layoutId) =>
            !string.IsNullOrEmpty(layoutId)
            && layoutId.Contains("courtyard", StringComparison.OrdinalIgnoreCase);

        public static bool IsCourtyardAllowed(float targetW, float targetD) =>
            targetW >= CourtyardMinSpanM && targetD >= CourtyardMinSpanM;

        public static float ResolveInteriorDoorwayWidth(bool isResidential) =>
            isResidential
                ? MathF.Max(ResidentialInteriorDoorwayWidthM, BuildingWallSegmentBuilder.InteriorDoorwayWidthM)
                : BuildingWallSegmentBuilder.InteriorDoorwayWidthM;

        public static bool IsResidentialBlueprintOrUse(string blueprintId, string useOrKind)
        {
            if (GodotInteriorBindingsLoader.IsResidentialUse(useOrKind)) return true;
            return !string.IsNullOrWhiteSpace(blueprintId)
                && blueprintId.StartsWith("house", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ShouldUseSpaciousCompactPlan(float w, float d, int rawFloor0RoomCount, float avgMinSpanM)
        {
            var area = MathF.Max(1f, w) * MathF.Max(1f, d);
            if (area <= CompactHouseMaxAreaSqM) return true;
            return rawFloor0RoomCount > 6 && avgMinSpanM < MinRoomySpanM;
        }

        public static float ComputeAverageMinSpan(IReadOnlyList<OrchScaledRoom> rooms)
        {
            if (rooms == null || rooms.Count == 0) return 0f;
            var sum = 0f;
            for (var i = 0; i < rooms.Count; i++)
                sum += MathF.Min(rooms[i].Rect.Width, rooms[i].Rect.Depth);
            return sum / rooms.Count;
        }

        public static float ComputeScaledAverageMinSpan(IndoorLayoutDef layout, float w, float d)
        {
            if (layout == null || layout.Levels.Count == 0 || layout.Levels[0].Rooms.Count == 0) return 0f;
            BuildingWallSegmentBuilder.FitLayoutRoomsToFootprint(layout, w, d, out _, out _, out var sx, out var sz);
            var rooms = layout.Levels[0].Rooms;
            var sum = 0f;
            for (var i = 0; i < rooms.Count; i++)
            {
                var rw = (rooms[i].MaxX - rooms[i].MinX) * sx;
                var rd = (rooms[i].MaxZ - rooms[i].MinZ) * sz;
                sum += MathF.Min(rw, rd);
            }
            return sum / rooms.Count;
        }

        /// <summary>
        /// Builds a spacious 4- or 5-room residential layout centered at (0, 0) for GodotBuildingLayoutLibrary.
        /// Every room is >= 2.60 m wide on standard footprints (>= 9.3 m wide for 5 rooms, 4 rooms below that).
        /// </summary>
        public static void BuildCenteredCompactHouseRooms(float targetW, float targetD, List<OrchScaledRoom> dest)
        {
            dest.Clear();
            var innerW = MathF.Max(4.2f, targetW - OuterMarginM * 2f);
            var innerD = MathF.Max(4.2f, targetD - OuterMarginM * 2f);
            var x0 = -innerW * 0.5f;
            var z0 = -innerD * 0.5f;
            var frontD = innerD * 0.54f;
            var rearD = innerD - frontD;
            var livingW = innerW * 0.54f;
            var kitchenW = innerW - livingW;

            dest.Add(new("l0_living", "LivingRoom", "Living Room", new InteriorRectXZ(x0, z0, livingW, frontD)));
            dest.Add(new("l0_kitchen", "Kitchen", "Kitchen", new InteriorRectXZ(x0 + livingW, z0, kitchenW, frontD)));

            var rz = z0 + frontD;
            if (innerW >= 8.4f && innerD >= 6.4f)
            {
                var bedW = innerW * 0.38f;
                var hallW = innerW * 0.31f;
                var bathW = innerW - bedW - hallW;
                dest.Add(new("l0_bedroom", "Bedroom", "Bedroom", new InteriorRectXZ(x0, rz, bedW, rearD)));
                dest.Add(new("l0_hallway", "Hallway", "Hallway", new InteriorRectXZ(x0 + bedW, rz, hallW, rearD)));
                dest.Add(new("l0_bathroom", "Bathroom", "Bathroom", new InteriorRectXZ(x0 + bedW + hallW, rz, bathW, rearD)));
                return;
            }

            var smallBedW = innerW * 0.56f;
            dest.Add(new("l0_bedroom", "Bedroom", "Bedroom", new InteriorRectXZ(x0, rz, smallBedW, rearD)));
            dest.Add(new("l0_bathroom", "Bathroom", "Bathroom", new InteriorRectXZ(x0 + smallBedW, rz, innerW - smallBedW, rearD)));
        }

        /// <summary>
        /// Populates [0..w, 0..d] footprint-space spacious rooms for GodotInteriorDresser when a residential
        /// building is compact (<= 120 m²) or its matched JSON layout has overcrowded micro-rooms.
        /// </summary>
        public static bool TryPopulateSpaciousResidentialMap(
            WorldSimBuildingMeta b, IndoorLayoutDef matchedLayout, string blueprintId,
            float w, float d, float kitCx, float kitCz,
            Dictionary<string, InteriorRectXZ[]> destRects, out Vector2 centerXZ, out float storeyH)
        {
            centerXZ = Vector2.Zero;
            storeyH = MinResidentialStoreyHeightM;
            var useOrKind = b != null ? (b.Use ?? b.Kind.ToString()) : blueprintId;
            if (!IsResidentialBlueprintOrUse(blueprintId, useOrKind)) return false;

            var rawCount = matchedLayout != null && matchedLayout.Levels.Count > 0 ? matchedLayout.Levels[0].Rooms.Count : 0;
            var avgSpan = matchedLayout != null ? ComputeScaledAverageMinSpan(matchedLayout, w, d) : 0f;
            var rawIsCourtyard = matchedLayout != null && IsCourtyardLayout(matchedLayout.Name) && !IsCourtyardAllowed(w, d);
            if (!rawIsCourtyard && !ShouldUseSpaciousCompactPlan(w, d, rawCount, avgSpan)) return false;

            PopulateFootprintCompactRooms(w, d, destRects, floor0List: null);
            centerXZ = new Vector2(w * 0.5f - kitCx, d * 0.5f + kitCz);
            storeyH = matchedLayout != null
                ? MathF.Max(MinResidentialStoreyHeightM, matchedLayout.StoreyHeight)
                : MinResidentialStoreyHeightM;
            return true;
        }

        public static bool TryPopulateSpaciousResidentialFloor0(
            WorldSimBuildingMeta b, IndoorLayoutDef matchedLayout, string blueprintId,
            float w, float d, List<InteriorRectXZ> outRooms, out Vector2 centerXZ)
        {
            centerXZ = Vector2.Zero;
            var useOrKind = b != null ? (b.Use ?? b.Kind.ToString()) : blueprintId;
            if (!IsResidentialBlueprintOrUse(blueprintId, useOrKind)) return false;

            var rawCount = matchedLayout != null && matchedLayout.Levels.Count > 0 ? matchedLayout.Levels[0].Rooms.Count : 0;
            var avgSpan = matchedLayout != null ? ComputeScaledAverageMinSpan(matchedLayout, w, d) : 0f;
            var rawIsCourtyard = matchedLayout != null && IsCourtyardLayout(matchedLayout.Name) && !IsCourtyardAllowed(w, d);
            if (!rawIsCourtyard && !ShouldUseSpaciousCompactPlan(w, d, rawCount, avgSpan)) return false;

            outRooms.Clear();
            PopulateFootprintCompactRooms(w, d, destRects: null, floor0List: outRooms);
            centerXZ = new Vector2(w * 0.5f, d * 0.5f);
            return true;
        }

        public static float ResolveStoreyHeight(WorldSimBuildingMeta b, IndoorLayoutDef layout, string blueprintId)
        {
            var raw = layout != null ? MathF.Max(2.6f, layout.StoreyHeight) : 3.0f;
            var useOrKind = b != null ? (b.Use ?? b.Kind.ToString()) : blueprintId;
            return IsResidentialBlueprintOrUse(blueprintId, useOrKind) ? MathF.Max(MinResidentialStoreyHeightM, raw) : raw;
        }

        private static void PopulateFootprintCompactRooms(
            float w, float d, Dictionary<string, InteriorRectXZ[]> destRects, List<InteriorRectXZ> floor0List)
        {
            var innerW = MathF.Max(4.2f, w - OuterMarginM * 2f);
            var innerD = MathF.Max(4.2f, d - OuterMarginM * 2f);
            var x0 = (w - innerW) * 0.5f;
            var z0 = (d - innerD) * 0.5f;
            var frontD = innerD * 0.54f;
            var rearD = innerD - frontD;
            var livingW = innerW * 0.54f;
            var kitchenW = innerW - livingW;

            var living = new InteriorRectXZ(x0, z0, livingW, frontD);
            var kitchen = new InteriorRectXZ(x0 + livingW, z0, kitchenW, frontD);
            var rz = z0 + frontD;

            InteriorRectXZ bedroom, bathroom;
            InteriorRectXZ? hallway = null;
            if (innerW >= 8.4f && innerD >= 6.4f)
            {
                var bedW = innerW * 0.38f;
                var hallW = innerW * 0.31f;
                bedroom = new InteriorRectXZ(x0, rz, bedW, rearD);
                hallway = new InteriorRectXZ(x0 + bedW, rz, hallW, rearD);
                bathroom = new InteriorRectXZ(x0 + bedW + hallW, rz, innerW - bedW - hallW, rearD);
            }
            else
            {
                var bedW = innerW * 0.56f;
                bedroom = new InteriorRectXZ(x0, rz, bedW, rearD);
                bathroom = new InteriorRectXZ(x0 + bedW, rz, innerW - bedW, rearD);
            }

            if (floor0List != null)
            {
                floor0List.Add(living);
                floor0List.Add(kitchen);
                floor0List.Add(bedroom);
                if (hallway.HasValue) floor0List.Add(hallway.Value);
                floor0List.Add(bathroom);
            }
            if (destRects == null) return;

            destRects.Clear();
            destRects["l0_living"] = new[] { living };
            destRects["l0_kitchen"] = new[] { kitchen };
            destRects["l0_bedroom"] = new[] { bedroom };
            if (hallway.HasValue) destRects["l0_hallway"] = new[] { hallway.Value };
            destRects["l0_bathroom"] = new[] { bathroom };
            destRects["l1_bedroom_master"] = new[] { bedroom };
            destRects["l1_bedroom_guest"] = new[] { living };
            destRects["l1_bathroom"] = new[] { bathroom };
        }
    }
}
