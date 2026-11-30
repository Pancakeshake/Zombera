// Canonical Track D building room layouts (room rects, footprint center, door clearances)
// plus converters from baked Unity HousePlanData so runtime, editor validation, and offline
// tests share deterministic room geometry without external template JSON dependencies.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public sealed class InteriorCanonicalLayout
    {
        public string BuildingId { get; }
        public Vector2 LayoutCenterXZ { get; }
        public float DefaultStoreyHeight { get; }
        public IReadOnlyDictionary<string, Rect[]> RoomRects { get; }
        public IReadOnlyList<InteriorDoorExclusion> DoorExclusions { get; }

        public InteriorCanonicalLayout(
            string buildingId,
            Vector2 layoutCenterXZ,
            float defaultStoreyHeight,
            Dictionary<string, Rect[]> roomRects,
            List<InteriorDoorExclusion> doorExclusions)
        {
            BuildingId = buildingId;
            LayoutCenterXZ = layoutCenterXZ;
            DefaultStoreyHeight = defaultStoreyHeight;
            RoomRects = roomRects;
            DoorExclusions = doorExclusions;
        }
    }

    public static class InteriorCanonicalRoomLayouts
    {
        private const float DefaultDoorPad = 0.72f;
        private static Dictionary<string, InteriorCanonicalLayout> _layouts;

        public static bool TryGet(string buildingId, out InteriorCanonicalLayout layout)
        {
            layout = null;
            if (string.IsNullOrWhiteSpace(buildingId)) return false;
            EnsureBuilt();
            return _layouts.TryGetValue(buildingId, out layout);
        }

        public static Dictionary<string, Rect[]> BuildRoomRectsFromPlan(HousePlanData plan)
        {
            var result = new Dictionary<string, Rect[]>(StringComparer.OrdinalIgnoreCase);
            if (plan == null || plan.rooms == null || plan.rooms.Length == 0) return result;

            var count = plan.rooms.Length;
            var hasCell = new bool[count];
            var minX = new float[count];
            var maxX = new float[count];
            var minZ = new float[count];
            var maxZ = new float[count];
            AccumulatePlanRoomBounds(plan, hasCell, minX, maxX, minZ, maxZ);

            for (var r = 0; r < count; r++)
            {
                if (!hasCell[r] || plan.rooms[r] == null || string.IsNullOrWhiteSpace(plan.rooms[r].name)) continue;
                var key = plan.rooms[r].name;
                result[key] = new[] { Rect.MinMaxRect(minX[r], minZ[r], maxX[r], maxZ[r]) };
            }

            return result;
        }

        public static List<InteriorDoorExclusion> BuildDoorExclusionsFromPlan(HousePlanData plan, float pad = DefaultDoorPad)
        {
            var list = new List<InteriorDoorExclusion>();
            if (plan == null || plan.doors == null || plan.doors.Length == 0) return list;

            var cs = plan.cellSize;
            for (var i = 0; i < plan.doors.Length; i++)
            {
                var d = plan.doors[i];
                if (d == null) continue;
                var inset = Mathf.Min(0.08f, cs * 0.1f);
                var bounds = d.vertical
                    ? new InteriorBoundsXZ(
                        plan.originLocal.x + d.line * cs - pad,
                        plan.originLocal.x + d.line * cs + pad,
                        plan.originLocal.z + d.span * cs + inset,
                        plan.originLocal.z + (d.span + 1) * cs - inset)
                    : new InteriorBoundsXZ(
                        plan.originLocal.x + d.span * cs + inset,
                        plan.originLocal.x + (d.span + 1) * cs - inset,
                        plan.originLocal.z + d.line * cs - pad,
                        plan.originLocal.z + d.line * cs + pad);

                list.Add(new InteriorDoorExclusion
                {
                    FloorLevel = d.storey,
                    Label = d.isFront ? "front_door" : "door",
                    BoundsXZ = bounds
                });
            }

            return list;
        }

        private static void AccumulatePlanRoomBounds(
            HousePlanData plan,
            bool[] hasCell,
            float[] minX,
            float[] maxX,
            float[] minZ,
            float[] maxZ)
        {
            var cs = plan.cellSize;
            for (var s = 0; s < plan.storeyCount; s++)
                AccumulateStoreyRoomBounds(plan, s, cs, hasCell, minX, maxX, minZ, maxZ);
        }

        private static void AccumulateStoreyRoomBounds(
            HousePlanData plan,
            int storey,
            float cs,
            bool[] hasCell,
            float[] minX,
            float[] maxX,
            float[] minZ,
            float[] maxZ)
        {
            for (var z = 0; z < plan.depth; z++)
            {
                for (var x = 0; x < plan.width; x++)
                {
                    var roomIdx = plan.RoomAt(storey, x, z);
                    if (roomIdx < 0 || roomIdx >= hasCell.Length) continue;
                    var x0 = plan.originLocal.x + x * cs;
                    var z0 = plan.originLocal.z + z * cs;
                    ExpandBounds(roomIdx, x0, z0, x0 + cs, z0 + cs, hasCell, minX, maxX, minZ, maxZ);
                }
            }
        }

        private static void ExpandBounds(
            int idx, float x0, float z0, float x1, float z1,
            bool[] hasCell, float[] minX, float[] maxX, float[] minZ, float[] maxZ)
        {
            if (!hasCell[idx])
            {
                hasCell[idx] = true;
                minX[idx] = x0; maxX[idx] = x1;
                minZ[idx] = z0; maxZ[idx] = z1;
                return;
            }

            if (x0 < minX[idx]) minX[idx] = x0;
            if (x1 > maxX[idx]) maxX[idx] = x1;
            if (z0 < minZ[idx]) minZ[idx] = z0;
            if (z1 > maxZ[idx]) maxZ[idx] = z1;
        }

        private static void EnsureBuilt()
        {
            if (_layouts != null) return;
            _layouts = new Dictionary<string, InteriorCanonicalLayout>(StringComparer.OrdinalIgnoreCase)
            {
                ["corner-shop"] = BuildCornerShop(),
                ["house-two-storey"] = BuildHouseTwoStorey(),
                ["clinic"] = BuildClinic()
            };
        }

        private static InteriorCanonicalLayout BuildCornerShop()
        {
            var center = new Vector2(6f, 7f);
            var rooms = new Dictionary<string, Rect[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["l0_shop"] = R(0, 0, 9, 8),
                ["l0_counter"] = R(0, 8, 5, 10.5f),
                ["l0_stock"] = R(0, 10.5f, 5, 14),
                ["l0_office"] = R(5, 10.5f, 9.5f, 14),
                ["l0_wc"] = R(9.5f, 10.5f, 12, 14),
                ["l0_hall"] = R(5, 8, 12, 10.5f),
                ["l0_stair"] = R(9, 0, 12, 8),
                ["l1_living"] = R(0, 0, 6, 8),
                ["l1_kitchen"] = R(6, 0, 9, 6),
                ["l1_bedroom_1"] = R(0, 8, 6, 14),
                ["l1_bedroom_2"] = R(6, 10.5f, 12, 14),
                ["l1_bathroom"] = R(9, 8, 12, 10.5f),
                ["l1_hall"] = R(6, 6, 9, 10.5f),
                ["l1_stair"] = R(9, 0, 12, 8)
            };
            var doors = new List<InteriorDoorExclusion>
            {
                Door(0, true, 0f, 10f, 1.5f, center),
                Door(0, true, 14f, 3f, 1.5f, center),
                Door(0, true, 10.5f, 10f, 1.5f, center),
                Door(0, true, 10.5f, 1f, 1.5f, center),
                Door(0, true, 10.5f, 6f, 1.5f, center),
                Door(0, true, 8f, 10f, 1.5f, center),
                Door(0, true, 8f, 6f, 1.5f, center),
                Door(1, true, 10.5f, 6.5f, 1.5f, center),
                Door(1, false, 6f, 6.5f, 1f, center),
                Door(1, false, 6f, 8.5f, 1f, center),
                Door(1, false, 9f, 8.5f, 1f, center)
            };
            return new InteriorCanonicalLayout("corner-shop", center, 3f, rooms, doors);
        }

        private static InteriorCanonicalLayout BuildHouseTwoStorey()
        {
            var center = new Vector2(8.5f, 7f);
            var rooms = new Dictionary<string, Rect[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["l0_garage"] = R(0, 0, 6, 6.5f),
                ["l0_entry"] = R(13.5f, 2, 17, 6.5f),
                ["l0_office"] = R(13.5f, 6.5f, 17, 10),
                ["l0_hall"] = R(6, 4.5f, 13.5f, 6.5f),
                ["l0_stairwell"] = R(6, 2, 13.5f, 4.5f),
                ["l0_powder"] = R(6, 6.5f, 8.5f, 10),
                ["l0_laundry"] = R(0, 6.5f, 3.5f, 10),
                ["l0_pantry"] = R(3.5f, 6.5f, 6, 10),
                ["l0_kitchen"] = R(0, 10, 6, 14),
                ["l0_dining"] = R(6, 10, 10, 14),
                ["l0_living"] = new[] { Rect.MinMaxRect(8.5f, 6.5f, 13.5f, 10f), Rect.MinMaxRect(10f, 10f, 17f, 14f) },
                ["l1_stairwell"] = R(6, 2, 13.5f, 4.5f),
                ["l1_hall"] = R(11.5f, 4.5f, 13.5f, 14),
                ["l1_lounge"] = R(8.5f, 4.5f, 11.5f, 7.5f),
                ["l1_family_bathroom"] = R(6, 4.5f, 8.5f, 7.5f),
                ["l1_main_bedroom"] = R(6, 10, 11.5f, 14),
                ["l1_ensuite"] = R(6, 7.5f, 9, 10),
                ["l1_robe"] = R(9, 7.5f, 11.5f, 10),
                ["l1_bedroom_2"] = R(13.5f, 2, 17, 6.5f),
                ["l1_bedroom_3"] = R(13.5f, 6.5f, 17, 10),
                ["l1_bedroom_4"] = R(13.5f, 10, 17, 14)
            };
            var doors = new List<InteriorDoorExclusion>
            {
                Door(0, true, 0f, 1f, 2f, center),
                Door(0, true, 0f, 3f, 2f, center),
                Door(0, true, 14f, 14f, 2f, center),
                Door(0, true, 2f, 14.5f, 1.5f, center),
                Door(0, false, 0f, 7f, 1f, center),
                Door(0, true, 10f, 1f, 1.5f, center),
                Door(0, true, 10f, 4f, 1.5f, center),
                Door(0, true, 6.5f, 14.5f, 1f, center),
                Door(0, true, 6.5f, 6.5f, 1.5f, center),
                Door(0, false, 6f, 5f, 1f, center),
                Door(1, true, 10f, 7f, 1f, center),
                Door(1, true, 10f, 9.5f, 1f, center),
                Door(1, false, 11.5f, 11f, 1f, center),
                Door(1, false, 13.5f, 11f, 1f, center),
                Door(1, false, 13.5f, 5f, 1f, center),
                Door(1, false, 13.5f, 7.5f, 1f, center),
                Door(1, false, 8.5f, 5f, 1f, center)
            };
            return new InteriorCanonicalLayout("house-two-storey", center, 3f, rooms, doors);
        }

        private static InteriorCanonicalLayout BuildClinic()
        {
            var center = new Vector2(11f, 8f);
            var rooms = new Dictionary<string, Rect[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["l0_accessible_wc"] = R(0, 0, 3.5f, 3),
                ["l0_cleaner"] = R(0, 3, 3.5f, 6),
                ["l0_patient_wc"] = R(5, 0, 8, 2),
                ["l0_staff_wc"] = R(5, 2, 8, 4),
                ["l0_store"] = R(5, 4, 8, 6),
                ["l0_treatment"] = R(0, 6, 3.5f, 10.5f),
                ["l0_records"] = R(5, 6, 8, 10.5f),
                ["l0_entry"] = R(8, 6, 10.5f, 10.5f),
                ["l0_reception"] = R(10.5f, 6, 16.5f, 10.5f),
                ["l0_pathology"] = R(16.5f, 6, 19, 10.5f),
                ["l0_nurses"] = R(19, 6, 22, 10.5f),
                ["l0_corridor"] = new[] { Rect.MinMaxRect(0f, 10.5f, 22f, 12f), Rect.MinMaxRect(3.5f, 0f, 5f, 10.5f) },
                ["l0_consult_1"] = R(0, 12, 4, 16),
                ["l0_consult_2"] = R(4, 12, 8, 16),
                ["l0_consult_3"] = R(8, 12, 12, 16),
                ["l0_consult_4"] = R(12, 12, 16, 16),
                ["l0_manager"] = R(16, 12, 19, 16),
                ["l0_staff_room"] = R(19, 12, 22, 16)
            };
            var doors = new List<InteriorDoorExclusion>
            {
                Door(0, true, 16f, 20f, 1f, center),
                Door(0, true, 6f, 8.5f, 1.5f, center),
                Door(0, false, 0f, 9f, 1f, center),
                Door(0, true, 10.5f, 0.5f, 1.5f, center),
                Door(0, true, 10.5f, 17f, 1f, center),
                Door(0, true, 10.5f, 19.5f, 1.5f, center),
                Door(0, true, 10.5f, 5.5f, 1.5f, center),
                Door(0, true, 12f, 0.5f, 1.5f, center),
                Door(0, true, 12f, 12.5f, 1.5f, center),
                Door(0, true, 12f, 16.5f, 1.5f, center),
                Door(0, true, 12f, 19.5f, 1.5f, center),
                Door(0, true, 12f, 4.5f, 1.5f, center),
                Door(0, true, 12f, 8.5f, 1.5f, center),
                Door(0, false, 3.5f, 0.5f, 1.5f, center),
                Door(0, false, 3.5f, 3.5f, 1.5f, center),
                Door(0, false, 5f, 0.5f, 1f, center),
                Door(0, false, 5f, 2.5f, 1f, center),
                Door(0, false, 5f, 4.5f, 1f, center)
            };
            return new InteriorCanonicalLayout("clinic", center, 3f, rooms, doors);
        }

        private static Rect[] R(float x0, float z0, float x1, float z1) =>
            new[] { Rect.MinMaxRect(x0, z0, x1, z1) };

        private static InteriorDoorExclusion Door(
            int floor, bool alongX, float line, float start, float width, Vector2 center, float pad = DefaultDoorPad)
        {
            var x0 = alongX ? start + 0.08f : line - pad;
            var x1 = alongX ? start + width - 0.08f : line + pad;
            var z0 = alongX ? line - pad : start + 0.08f;
            var z1 = alongX ? line + pad : start + width - 0.08f;
            var wz0 = -(z0 - center.y);
            var wz1 = -(z1 - center.y);

            return new InteriorDoorExclusion
            {
                FloorLevel = floor,
                Label = "door",
                BoundsXZ = new InteriorBoundsXZ(
                    x0 - center.x,
                    x1 - center.x,
                    Mathf.Min(wz0, wz1),
                    Mathf.Max(wz0, wz1))
            };
        }
    }
}
