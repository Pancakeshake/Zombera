using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WaterRockPlanner
    {
        // ---- A. Ocean foreshore -------------------------------------------------------------

        private static void PlanCoast(
            HydrologyPlan plan, LandformField field, int seed, float seaLevelWorldY,
            List<RockPlacement> rocks)
        {
            var added = 0;
            for (var z = 0; z < plan.Height; z++)
            for (var x = 0; x < plan.Width; x++)
            {
                if (added >= CoastCap)
                    return;

                if (plan.WaterClass[plan.Index(x, z)] != WorldWaterClass.None)
                    continue;

                if (!TryOceanNeighbours(plan, x, z, out var normal, out var oceanX, out var oceanZ))
                    continue;

                var centre = CellCentre(plan, x, z);
                if (!IsFinite(centre))
                    continue;

                var slope = LandformFieldSampling.EstimateSlopeDegreesBilinear(field, centre.x, centre.y);
                if (!float.IsFinite(slope))
                    continue;

                PlanCoastCell(plan, field, seed, seaLevelWorldY, x, z, plan.Index(x, z), centre,
                    normal, oceanX, oceanZ, slope, rocks, ref added);
            }
        }

        private static void PlanCoastCell(
            HydrologyPlan plan, LandformField field, int seed, float seaLevelWorldY,
            int x, int z, int id, Vector2 centre, Vector2 normal, int oceanX, int oceanZ, float slope,
            List<RockPlacement> rocks, ref int added)
        {
            var tangent = new Vector2(-normal.y, normal.x);
            var yaw = Mathf.Atan2(tangent.x, tangent.y) * Mathf.Rad2Deg;

            if (slope < 6f)
            {
                AddBeachBoulder(field, seed, id, centre, yaw, rocks, ref added);
                return;
            }

            if (slope < 20f)
            {
                AddRockyWaterline(plan, seed, id, centre, normal, yaw, seaLevelWorldY, rocks, ref added);
                AddReef(plan, seed, id, oceanX, oceanZ, yaw, seaLevelWorldY, rocks, ref added);
                return;
            }

            AddSteepWaterline(plan, seed, id, centre, normal, yaw, seaLevelWorldY, rocks, ref added);
            AddSeaStack(plan, seed, id, x, z, normal, yaw, seaLevelWorldY, rocks, ref added);
        }

        private static void AddBeachBoulder(
            LandformField field, int seed, int id, Vector2 centre, float yaw,
            List<RockPlacement> rocks, ref int added)
        {
            if (Hash01(seed, 11, id) >= 0.12f)
                return;

            var pick = Hash01(seed, 12, id);
            var prefab = pick < 0.5f
                ? "SM_Shore_Boulder_Round_S"
                : pick < 0.85f
                    ? "SM_Shore_Boulder_Round_M"
                    : "SM_Shore_Boulder_Round_L";
            var scale = 0.8f + 0.4f * Hash01(seed, 13, id);
            var jitter = (Hash01(seed, 14, id) * 2f - 1f) * 15f;
            var ground = LandformFieldSampling.SampleBilinear(field, centre.x, centre.y);
            AddCapped(rocks, ref added, CoastCap, prefab,
                new Vector3(centre.x, ground, centre.y), yaw + jitter, scale, "Coast");
        }

        private static void AddRockyWaterline(
            HydrologyPlan plan, int seed, int id, Vector2 centre, Vector2 normal, float yaw,
            float seaLevelWorldY, List<RockPlacement> rocks, ref int added)
        {
            if (Hash01(seed, 21, id) >= 0.22f)
                return;

            var pick = Hash01(seed, 22, id);
            string prefab;
            if (pick < 0.10f)
                prefab = "SM_Shore_RockPool_A";
            else if (pick < 0.35f)
                prefab = "SM_Shore_Shelf_A";
            else
                prefab = PlatformVariant(Hash01(seed, 23, id));

            var scale = 0.9f + 0.2f * Hash01(seed, 24, id);
            var position = centre + normal * (0.5f * plan.CellSizeMeters);
            AddCapped(rocks, ref added, CoastCap, prefab,
                new Vector3(position.x, seaLevelWorldY, position.y), yaw, scale, "Coast");
        }

        private static void AddSteepWaterline(
            HydrologyPlan plan, int seed, int id, Vector2 centre, Vector2 normal, float yaw,
            float seaLevelWorldY, List<RockPlacement> rocks, ref int added)
        {
            if (Hash01(seed, 31, id) >= 0.15f)
                return;

            var prefab = Hash01(seed, 32, id) < 0.5f ? "SM_Shore_Shelf_A" : "SM_Shore_Platform_B";
            var scale = 0.9f + 0.2f * Hash01(seed, 33, id);
            var position = centre + normal * (0.5f * plan.CellSizeMeters);
            AddCapped(rocks, ref added, CoastCap, prefab,
                new Vector3(position.x, seaLevelWorldY, position.y), yaw, scale, "Coast");
        }

        private static string PlatformVariant(float pick)
        {
            if (pick < 1f / 3f)
                return "SM_Shore_Platform_A";
            return pick < 2f / 3f ? "SM_Shore_Platform_B" : "SM_Shore_Platform_C";
        }

        private static void AddReef(
            HydrologyPlan plan, int seed, int id, int oceanX, int oceanZ, float yaw,
            float seaLevelWorldY, List<RockPlacement> rocks, ref int added)
        {
            if (Hash01(seed, 25, id) >= 0.08f)
                return;

            var index = plan.Index(oceanX, oceanZ);
            var depth = plan.DepthMeters[index];
            if (!float.IsFinite(depth) || depth < 0.5f || depth > 3f)
                return;

            var centre = CellCentre(plan, oceanX, oceanZ);
            var prefab = Hash01(seed, 26, id) < 0.5f ? "SM_Shore_Reef_08_A" : "SM_Shore_Reef_08_B";
            AddCapped(rocks, ref added, CoastCap, prefab,
                new Vector3(centre.x, seaLevelWorldY, centre.y), yaw, 1f, "Coast");
        }

        private static void AddSeaStack(
            HydrologyPlan plan, int seed, int id, int x, int z, Vector2 normal,
            float yaw, float seaLevelWorldY, List<RockPlacement> rocks, ref int added)
        {
            if (Hash01(seed, 34, id) >= 0.02f)
                return;

            if (!TryFindStackCell(plan, x, z, normal, out var stackX, out var stackZ))
                return;

            var pick = Hash01(seed, 35, id);
            var prefab = pick < 0.5f
                ? "SM_Shore_Stack_S"
                : pick < 0.85f
                    ? "SM_Shore_Stack_M"
                    : "SM_Shore_Stack_L";
            if (Hash01(seed, 36, id) < 0.125f)
                prefab = "SM_Shore_Arch";

            var centre = CellCentre(plan, stackX, stackZ);
            AddCapped(rocks, ref added, CoastCap, prefab,
                new Vector3(centre.x, seaLevelWorldY, centre.y), yaw, 1f, "Coast");
        }

        private static bool TryFindStackCell(
            HydrologyPlan plan, int x, int z, Vector2 normal, out int stackX, out int stackZ)
        {
            stackX = 0;
            stackZ = 0;
            for (var distance = 2; distance <= 4; distance++)
            {
                var cx = x + Mathf.RoundToInt(normal.x * distance);
                var cz = z + Mathf.RoundToInt(normal.y * distance);
                if (cx < 0 || cz < 0 || cx >= plan.Width || cz >= plan.Height)
                    continue;

                var index = plan.Index(cx, cz);
                if (plan.WaterClass[index] != WorldWaterClass.Ocean)
                    continue;

                var depth = plan.DepthMeters[index];
                if (!float.IsFinite(depth) || depth < 2f || depth > 12f)
                    continue;

                stackX = cx;
                stackZ = cz;
                return true;
            }

            return false;
        }

        private static bool TryOceanNeighbours(
            HydrologyPlan plan, int x, int z, out Vector2 normal, out int oceanX, out int oceanZ)
        {
            var sum = Vector2.zero;
            var count = 0;
            oceanX = 0;
            oceanZ = 0;
            for (var k = 0; k < NeighbourOffsets.Length; k++)
            {
                var offset = NeighbourOffsets[k];
                var nx = x + (int)offset.x;
                var nz = z + (int)offset.y;
                if (nx < 0 || nz < 0 || nx >= plan.Width || nz >= plan.Height)
                    continue;
                if (plan.WaterClass[plan.Index(nx, nz)] != WorldWaterClass.Ocean)
                    continue;

                if (count == 0)
                {
                    oceanX = nx;
                    oceanZ = nz;
                }

                sum += offset;
                count++;
            }

            if (count == 0)
            {
                normal = Vector2.zero;
                return false;
            }

            normal = sum.normalized;
            return normal.sqrMagnitude > 0f;
        }
    }
}
