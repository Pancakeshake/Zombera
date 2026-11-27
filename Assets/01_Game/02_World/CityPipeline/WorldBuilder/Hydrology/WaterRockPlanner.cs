using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Places cliff-kit rocks along the ocean foreshore, lake shores and rivers.
    /// </summary>
    /// <remarks>
    ///     Runs inside BuildWaterSurfaces. Positions follow the kit's pivot rule: footprint centre in XZ, and
    ///     y = 0 at the waterline, so waterline pieces sit at the water surface and boulders/stones at the ground.
    /// </remarks>
    public static partial class WaterRockPlanner
    {
        public struct RockPlacement
        {
            public string Kind;
            public string Prefab;
            public Vector3 Position;
            public float YawDegrees;
            public float Scale; // uniform; 1 = the kit piece at its authored size
            public string Area;
        }

        private const int CoastCap = 4000;
        private const int LakeCap = 800;
        private const int RiverCap = 6000;

        private static readonly Vector2[] NeighbourOffsets =
        {
            new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f),
        };

        private struct Piece
        {
            public string Prefab;
            public string Kind;

            public Piece(string prefab, string kind)
            {
                Prefab = prefab;
                Kind = kind;
            }
        }

        private static readonly Piece[] Kit =
        {
            new Piece("SM_Shore_Platform_A", "platform"),
            new Piece("SM_Shore_Platform_B", "platform"),
            new Piece("SM_Shore_Platform_C", "platform"),
            new Piece("SM_Shore_RockPool_A", "rock_pool"),
            new Piece("SM_Shore_Reef_08_A", "reef"),
            new Piece("SM_Shore_Reef_08_B", "reef"),
            new Piece("SM_Shore_Stack_S", "sea_stack"),
            new Piece("SM_Shore_Stack_M", "sea_stack"),
            new Piece("SM_Shore_Stack_L", "sea_stack"),
            new Piece("SM_Shore_Arch", "sea_arch"),
            new Piece("SM_Shore_Shelf_A", "shelf"),
            new Piece("SM_Shore_Boulder_Round_S", "boulder_round"),
            new Piece("SM_Shore_Boulder_Round_M", "boulder_round"),
            new Piece("SM_Shore_Boulder_Round_L", "boulder_round"),
            new Piece("SM_Rock_River_A", "river_stone"),
            new Piece("SM_Rock_River_B", "river_stone"),
            new Piece("SM_Rock_River_C", "river_stone"),
        };

        public static List<RockPlacement> Plan(
            HydrologyPlan plan, LandformField field, int seed, float seaLevelWorldY)
        {
            var rocks = new List<RockPlacement>();
            if (plan == null || field == null)
                return rocks;

            PlanCoast(plan, field, seed, seaLevelWorldY, rocks);
            PlanLakes(plan, field, seed, rocks);
            PlanRivers(plan, field, seed, rocks);
            rocks.Sort(ComparePlacements);
            return rocks;
        }

        // ---- Shared helpers -----------------------------------------------------------------

        private static Vector2 CellCentre(HydrologyPlan plan, int x, int z) =>
            plan.OriginXZ + new Vector2(
                (x + 0.5f) * plan.CellSizeMeters,
                (z + 0.5f) * plan.CellSizeMeters);

        private static float ClosedLength(Vector2[] outline)
        {
            var total = 0f;
            for (var i = 0; i < outline.Length; i++)
                total += Vector2.Distance(outline[i], outline[(i + 1) % outline.Length]);
            return total;
        }

        private static Vector2 Centroid(Vector2[] outline)
        {
            var sum = Vector2.zero;
            for (var i = 0; i < outline.Length; i++)
                sum += outline[i];
            return sum / outline.Length;
        }

        private static void AddCapped(
            List<RockPlacement> rocks, ref int added, int cap, string prefab, Vector3 position,
            float yaw, float scale, string area)
        {
            if (added >= cap)
                return;
            if (Add(rocks, prefab, position, yaw, scale, area))
                added++;
        }

        private static bool Add(
            List<RockPlacement> rocks, string prefab, Vector3 position, float yaw, float scale,
            string area)
        {
            var piece = FindPiece(prefab);
            if (piece.Kind == null)
                return false;

            if (!IsFinite(position) || !float.IsFinite(scale) || scale <= 0f)
                return false;

            rocks.Add(new RockPlacement
            {
                Kind = piece.Kind,
                Prefab = prefab,
                Position = position,
                YawDegrees = yaw,
                Scale = scale,
                Area = area,
            });
            return true;
        }

        private static Piece FindPiece(string prefab)
        {
            for (var i = 0; i < Kit.Length; i++)
            {
                if (Kit[i].Prefab == prefab)
                    return Kit[i];
            }

            return default;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private static bool IsFinite(Vector2 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y);

        private static int ComparePlacements(RockPlacement a, RockPlacement b)
        {
            var order = string.CompareOrdinal(a.Area, b.Area);
            if (order != 0)
                return order;
            order = string.CompareOrdinal(a.Kind, b.Kind);
            if (order != 0)
                return order;
            order = a.Position.x.CompareTo(b.Position.x);
            return order != 0 ? order : a.Position.z.CompareTo(b.Position.z);
        }

        private static float Hash01(int seed, int salt, int id)
        {
            unchecked
            {
                var h = (uint)(seed * 73856093 ^ salt * 19349663 ^ id * 83492791);
                // Avalanche finaliser: neighbouring cell ids otherwise thin in a regular stripe pattern.
                h ^= h >> 16;
                h *= 0x7feb352dU;
                h ^= h >> 15;
                h *= 0x846ca68bU;
                h ^= h >> 16;
                return (h & 0xFFFF) / 65535f;
            }
        }
    }
}
