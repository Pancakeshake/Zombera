// Builds the plan-local haze geometry for one storey: a top quad per hidden cell plus side quads on the
// boundary between a hidden cell and an occupied, already-revealed cell. Caller-owned buffers, allocation-free
// once their capacity is warm.

using UnityEngine;

namespace Zombera.Interiors
{
    public static class HazeMeshBuilder
    {
        /// <summary>Clears and refills <paramref name="buffers"/>; returns the number of quads emitted.</summary>
        public static int Build(HousePlanData plan, int storey, InteriorVisibilityGrid grid, float hazeHeight,
                                Color32 hiddenColor, bool dimRemembered, byte rememberedAlpha, HazeMeshBuffers buffers)
        {
            if (plan == null || grid == null || buffers == null) return 0;
            buffers.Clear();
            if (!plan.InStorey(storey)) return 0;

            var rememberedColor = new Color32(hiddenColor.r, hiddenColor.g, hiddenColor.b, rememberedAlpha);
            var quads = 0;
            for (var z = 0; z < plan.depth; z++)
            for (var x = 0; x < plan.width; x++)
                quads += BuildCell(plan, storey, grid, x, z, hazeHeight, hiddenColor, rememberedColor,
                    dimRemembered, buffers);

            return quads;
        }

        private static int BuildCell(
            HousePlanData plan,
            int storey,
            InteriorVisibilityGrid grid,
            int x,
            int z,
            float hazeHeight,
            Color32 hiddenColor,
            Color32 rememberedColor,
            bool dimRemembered,
            HazeMeshBuffers buffers)
        {
            if (!plan.IsOccupied(storey, x, z)) return 0;
            if (!ShouldEmit(plan, storey, grid, x, z, dimRemembered, out var remembered)) return 0;

            var cellSize = plan.cellSize;
            var x0 = plan.originLocal.x + x * cellSize;
            var z0 = plan.originLocal.z + z * cellSize;
            var x1 = x0 + cellSize;
            var z1 = z0 + cellSize;
            var baseY = plan.StoreyBaseLocalY(storey);
            var topY = baseY + hazeHeight;
            var color = remembered ? rememberedColor : hiddenColor;

            AddTop(buffers, x0, x1, z0, z1, topY, color);
            if (!IsHidden(plan, storey, grid, x, z)) return 1;
            return 1 + AddSides(plan, storey, grid, x, z, x0, x1, z0, z1, baseY, topY, hiddenColor, buffers);
        }

        private static bool ShouldEmit(HousePlanData plan, int storey, InteriorVisibilityGrid grid,
                                       int x, int z, bool dimRemembered, out bool remembered)
        {
            remembered = false;
            var room = plan.roomAt[plan.CellIndex(storey, x, z)];
            bool revealed;
            bool visible;
            if (room >= 0)
            {
                revealed = grid.IsRoomRevealed(room);
                visible = grid.IsRoomVisible(room);
            }
            else
            {
                revealed = grid.IsCellRevealed(x, z);
                visible = IsRoomlessCellVisible(plan, storey, grid, x, z);
            }

            if (!revealed) return true;
            remembered = dimRemembered && !visible;
            return remembered;
        }

        private static bool IsHidden(HousePlanData plan, int storey, InteriorVisibilityGrid grid, int x, int z)
        {
            var room = plan.roomAt[plan.CellIndex(storey, x, z)];
            return room >= 0 ? !grid.IsRoomRevealed(room) : !grid.IsCellRevealed(x, z);
        }

        private static bool IsRoomlessCellVisible(HousePlanData plan, int storey, InteriorVisibilityGrid grid, int x, int z)
        {
            var centre = plan.CellCentreLocal(storey, x, z);
            var quarter = plan.cellSize * 0.25f;
            if (grid.IsLocalPointVisible(new Vector3(centre.x - quarter, centre.y, centre.z - quarter))) return true;
            if (grid.IsLocalPointVisible(new Vector3(centre.x + quarter, centre.y, centre.z - quarter))) return true;
            if (grid.IsLocalPointVisible(new Vector3(centre.x - quarter, centre.y, centre.z + quarter))) return true;
            return grid.IsLocalPointVisible(new Vector3(centre.x + quarter, centre.y, centre.z + quarter));
        }

        private static int AddSides(HousePlanData plan, int storey, InteriorVisibilityGrid grid, int x, int z,
                                    float x0, float x1, float z0, float z1, float baseY, float topY,
                                    Color32 color, HazeMeshBuffers buffers)
        {
            var count = 0;
            if (NeedsSide(plan, storey, grid, x + 1, z))
            {
                AddQuad(buffers,
                    new Vector3(x1, baseY, z1), new Vector3(x1, baseY, z0),
                    new Vector3(x1, topY, z0), new Vector3(x1, topY, z1), color);
                count++;
            }

            if (NeedsSide(plan, storey, grid, x - 1, z))
            {
                AddQuad(buffers,
                    new Vector3(x0, baseY, z0), new Vector3(x0, baseY, z1),
                    new Vector3(x0, topY, z1), new Vector3(x0, topY, z0), color);
                count++;
            }

            if (NeedsSide(plan, storey, grid, x, z + 1))
            {
                AddQuad(buffers,
                    new Vector3(x0, baseY, z1), new Vector3(x1, baseY, z1),
                    new Vector3(x1, topY, z1), new Vector3(x0, topY, z1), color);
                count++;
            }

            if (NeedsSide(plan, storey, grid, x, z - 1))
            {
                AddQuad(buffers,
                    new Vector3(x1, baseY, z0), new Vector3(x0, baseY, z0),
                    new Vector3(x0, topY, z0), new Vector3(x1, topY, z0), color);
                count++;
            }

            return count;
        }

        private static bool NeedsSide(HousePlanData plan, int storey, InteriorVisibilityGrid grid, int x, int z)
        {
            if (!plan.IsOccupied(storey, x, z)) return false;
            return !IsHidden(plan, storey, grid, x, z);
        }

        private static void AddTop(HazeMeshBuffers buffers, float x0, float x1, float z0, float z1,
                                   float topY, Color32 color)
        {
            AddQuad(buffers,
                new Vector3(x0, topY, z0), new Vector3(x0, topY, z1),
                new Vector3(x1, topY, z1), new Vector3(x1, topY, z0), color);
        }

        private static void AddQuad(HazeMeshBuffers buffers, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Color32 color)
        {
            var start = buffers.Vertices.Count;
            buffers.Vertices.Add(p0);
            buffers.Vertices.Add(p1);
            buffers.Vertices.Add(p2);
            buffers.Vertices.Add(p3);
            buffers.Colors.Add(color);
            buffers.Colors.Add(color);
            buffers.Colors.Add(color);
            buffers.Colors.Add(color);
            buffers.Indices.Add(start);
            buffers.Indices.Add(start + 1);
            buffers.Indices.Add(start + 2);
            buffers.Indices.Add(start);
            buffers.Indices.Add(start + 2);
            buffers.Indices.Add(start + 3);
        }
    }
}
