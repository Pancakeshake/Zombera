// Facing half of HouseSpawnPicker: yaw toward the room centroid, a wall-aware fallback for centroid-sized rooms,
// and the house's own Y rotation folded in with managed quaternion math (no Quaternion.Euler extern).

using UnityEngine;

namespace Zombera.Interiors
{
    public static partial class HouseSpawnPicker
    {
        private const float FacingMinimumDistance = 0.5f;

        private static float ResolveYaw(
            HouseInstance house, HousePlanData plan, int room, int cellX, int cellZ, Vector3 cellCentre)
        {
            var yaw = LocalYaw(plan, room, cellX, cellZ, cellCentre) + HouseYawDegrees(house.Rotation);
            if (yaw >= 360f) yaw -= 360f;
            if (yaw < 0f) yaw += 360f;
            return yaw;
        }

        private static float LocalYaw(HousePlanData plan, int room, int cellX, int cellZ, Vector3 cellCentre)
        {
            var centroidX = plan.originLocal.x + ((float)_roomSumX[room] / _roomCellCount[room] + 0.5f) * plan.cellSize;
            var centroidZ = plan.originLocal.z + ((float)_roomSumZ[room] / _roomCellCount[room] + 0.5f) * plan.cellSize;
            var dx = centroidX - cellCentre.x;
            var dz = centroidZ - cellCentre.z;
            if (dx * dx + dz * dz >= FacingMinimumDistance * FacingMinimumDistance)
                return YawFromDirection(dx, dz);

            return TryNearestBlockingEdge(plan, cellX, cellZ, out var edgeX, out var edgeZ)
                ? YawFromDirection(cellCentre.x - edgeX, cellCentre.z - edgeZ)
                : 0f;
        }

        private static bool TryNearestBlockingEdge(HousePlanData plan, int x, int z, out float edgeX, out float edgeZ)
        {
            edgeX = 0f;
            edgeZ = 0f;
            var cell = plan.cellSize;
            var originX = plan.originLocal.x;
            var originZ = plan.originLocal.z;
            var centreX = originX + (x + 0.5f) * cell;
            var centreZ = originZ + (z + 0.5f) * cell;
            var best = float.MaxValue;
            var found = false;

            TryBlockingEdge(plan.GetVEdge(0, x, z), originX + x * cell, centreZ, centreX, centreZ,
                ref best, ref found, ref edgeX, ref edgeZ);
            TryBlockingEdge(plan.GetVEdge(0, x + 1, z), originX + (x + 1) * cell, centreZ, centreX, centreZ,
                ref best, ref found, ref edgeX, ref edgeZ);
            TryBlockingEdge(plan.GetHEdge(0, z, x), centreX, originZ + z * cell, centreX, centreZ,
                ref best, ref found, ref edgeX, ref edgeZ);
            TryBlockingEdge(plan.GetHEdge(0, z + 1, x), centreX, originZ + (z + 1) * cell, centreX, centreZ,
                ref best, ref found, ref edgeX, ref edgeZ);
            return found;
        }

        private static void TryBlockingEdge(HouseEdgeKind kind, float midX, float midZ, float centreX, float centreZ,
            ref float best, ref bool found, ref float edgeX, ref float edgeZ)
        {
            if (kind == HouseEdgeKind.None || kind == HouseEdgeKind.Arch) return;

            var dx = midX - centreX;
            var dz = midZ - centreZ;
            var distance = dx * dx + dz * dz;
            if (found && distance >= best) return;

            best = distance;
            found = true;
            edgeX = midX;
            edgeZ = midZ;
        }

        private static float YawFromDirection(float dx, float dz) =>
            Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;

        private static float HouseYawDegrees(Quaternion rotation)
        {
            if (rotation.x == 0f && rotation.y == 0f && rotation.z == 0f && rotation.w == 0f) return 0f;

            var sin = 2f * (rotation.w * rotation.y + rotation.x * rotation.z);
            var cos = 1f - 2f * (rotation.y * rotation.y + rotation.z * rotation.z);
            return Mathf.Atan2(sin, cos) * Mathf.Rad2Deg;
        }
    }
}
