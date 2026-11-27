using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>The inland rock kit: piece names, roles and Blender dimensions.</summary>
    public static partial class WorldRockScatter
    {
        private const string ScreePatchRole = "scree_patch";
        private const string PinnacleRole = "pinnacle";
        private const string OutcropRole = "outcrop";
        private const string BoulderRole = "boulder_xl";
        private const string GroundSlabRole = "ground_slab";

        private enum RockRole : byte
        {
            BoulderXl,
            Outcrop,
            Pinnacle,
            GroundSlab,
            ScreePatch
        }

        private readonly struct KitEntry
        {
            public readonly string Piece;
            public readonly RockRole Role;
            public readonly Vector3 Dims;

            public KitEntry(string piece, RockRole role, Vector3 dims)
            {
                Piece = piece;
                Role = role;
                Dims = dims;
            }
        }

        // Blender dims: x, y, z with z up. Only these inland pieces; river stones and cliff/foreshore belong elsewhere.
        private static readonly KitEntry[] Kit =
        {
            new("SM_Rock_Boulder_XL_A", RockRole.BoulderXl, new Vector3(3.5f, 2.7f, 2.5f)),
            new("SM_Rock_Boulder_XL_B", RockRole.BoulderXl, new Vector3(4.8f, 5.0f, 4.0f)),
            new("SM_Rock_Outcrop_S", RockRole.Outcrop, new Vector3(3.5f, 3.0f, 3.0f)),
            new("SM_Rock_Outcrop_M", RockRole.Outcrop, new Vector3(7.0f, 5.5f, 6.0f)),
            new("SM_Rock_Outcrop_L", RockRole.Outcrop, new Vector3(11.0f, 8.6f, 9.2f)),
            new("SM_Rock_Pinnacle_A", RockRole.Pinnacle, new Vector3(4.2f, 4.6f, 8.2f)),
            new("SM_Rock_Pinnacle_B", RockRole.Pinnacle, new Vector3(5.8f, 5.9f, 14.2f)),
            new("SM_Rock_GroundSlab_A", RockRole.GroundSlab, new Vector3(3.0f, 2.0f, 0.7f)),
            new("SM_Rock_GroundSlab_B", RockRole.GroundSlab, new Vector3(5.0f, 3.0f, 0.7f)),
            new("SM_Rock_Scree_Patch_A", RockRole.ScreePatch, new Vector3(6.0f, 5.9f, 0.9f)),
            new("SM_Rock_Scree_Patch_B", RockRole.ScreePatch, new Vector3(10.2f, 5.2f, 1.0f))
        };

        public static bool TryGetDims(string piece, out Vector3 blenderDims)
        {
            for (var i = 0; i < Kit.Length; i++)
            {
                if (Kit[i].Piece != piece)
                    continue;
                blenderDims = Kit[i].Dims;
                return true;
            }

            blenderDims = default;
            return false;
        }

        private static string PickPiece(RockRole role, float pick, float tpi)
        {
            if (role == RockRole.Outcrop)
                return tpi < 10f ? "SM_Rock_Outcrop_S" : tpi < 16f ? "SM_Rock_Outcrop_M" : "SM_Rock_Outcrop_L";

            var count = 0;
            for (var i = 0; i < Kit.Length; i++)
                if (Kit[i].Role == role)
                    count++;
            var index = Mathf.Clamp((int)(pick * count), 0, count - 1);
            for (var i = 0; i < Kit.Length; i++)
            {
                if (Kit[i].Role != role)
                    continue;
                if (index == 0)
                    return Kit[i].Piece;
                index--;
            }

            return Kit[0].Piece;
        }

        private static string RoleName(RockRole role)
        {
            switch (role)
            {
                case RockRole.ScreePatch:
                    return ScreePatchRole;
                case RockRole.Pinnacle:
                    return PinnacleRole;
                case RockRole.Outcrop:
                    return OutcropRole;
                case RockRole.BoulderXl:
                    return BoulderRole;
                default:
                    return GroundSlabRole;
            }
        }
    }
}
